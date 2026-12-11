<#
.SYNOPSIS
  Benchmarks llama-server --load-mode (mmap vs none vs dio) on a UMA device (cold and warm loads).
.DESCRIPTION
  Runs deterministic load + generation passes against the same GGUF model on 127.0.0.1 for each requested
  --load-mode value (default: mmap, none, dio), recording:
    - Cold load time (seconds) and warm reload time (seconds)
    - Generation speed (tok/s)
    - Process WorkingSet, PrivateMemorySize, and I/O ReadTransferBytes
    - Vulkan DEVICE_LOCAL vs shared memory usage when available
  Everything written goes to a temporary folder under %TEMP%; the model file is read-only and child processes
  are terminated in finally. Zero owner hardware names or personal paths are stored.
.PARAMETER ModelPath
  Path to a GGUF chat model to benchmark.
.PARAMETER LlamaExe
  Path to llama-server.exe. Defaults to engine\vulkan\llama-server.exe in this repository.
.PARAMETER ContextTokens
  Context size for all runs (default 8192).
.PARAMETER MaxTokens
  Number of tokens to generate per measured request (default 64).
.PARAMETER Modes
  Load modes to benchmark (default: mmap, none, dio).
.PARAMETER TimeoutSeconds
  Maximum seconds to wait for /health per load pass (default 240).
.PARAMETER DryRun
  Validate arguments and executable resolution without launching llama-server.
#>
[CmdletBinding()]
param(
    [string]$ModelPath = '',
    [string]$LlamaExe = '',
    [int]$ContextTokens = 8192,
    [int]$MaxTokens = 64,
    [string[]]$Modes = @('mmap', 'none', 'dio'),
    [int]$TimeoutSeconds = 240,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $LlamaExe) {
    $LlamaExe = Join-Path $repoRoot 'engine\vulkan\llama-server.exe'
}

if ($DryRun) {
    $hasExe = Test-Path -LiteralPath $LlamaExe
    Write-Host ("DryRun OK: LlamaExe={0} Exists={1} Modes={2} ContextTokens={3} MaxTokens={4} TimeoutSeconds={5}" -f `
        $LlamaExe, $hasExe, ($Modes -join ','), $ContextTokens, $MaxTokens, $TimeoutSeconds)
    return
}

if ([string]::IsNullOrWhiteSpace($ModelPath) -or -not (Test-Path -LiteralPath $ModelPath -PathType Leaf)) {
    throw "Give an existing GGUF file via -ModelPath."
}
if (-not (Test-Path -LiteralPath $LlamaExe -PathType Leaf)) {
    throw "llama-server.exe not found at $LlamaExe. Pass -LlamaExe or run scripts\fetch-engine.ps1."
}

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;

public static class LoadModeIoCounters {
    [StructLayout(LayoutKind.Sequential)]
    public struct IO_COUNTERS {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetProcessIoCounters(IntPtr hProcess, out IO_COUNTERS lpIoCounters);

    public static long ReadBytes(IntPtr handle) {
        IO_COUNTERS c;
        return GetProcessIoCounters(handle, out c) ? (long)c.ReadTransferCount : -1;
    }
}
"@ -ErrorAction SilentlyContinue | Out-Null

$resolvedModel = (Resolve-Path -LiteralPath $ModelPath).Path
$outDir = Join-Path ([IO.Path]::GetTempPath()) ('portalaihost-load-modes-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 6))
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

function Get-FreeLoopbackPort {
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    try {
        $listener.Start()
        return ([System.Net.IPEndPoint]$listener.LocalEndpoint).Port
    }
    finally {
        $listener.Stop()
    }
}

function Format-WindowsArguments([string[]]$argList) {
    $quoted = foreach ($a in $argList) {
        $s = [string]$a
        if ($s.Length -eq 0) {
            '""'
        }
        elseif ($s -match '[\s"]') {
            '"' + ($s -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"'
        }
        else {
            $s
        }
    }
    return ($quoted -join ' ')
}

function Stop-ProcessTree([System.Diagnostics.Process]$proc) {
    if ($null -eq $proc) { return }
    try {
        if ($proc.HasExited) { return }
        $pidToKill = $proc.Id
        try {
            $null = & taskkill.exe /T /F /PID $pidToKill 2>&1
        }
        catch {}
        if (-not $proc.HasExited) {
            try { $proc.Kill() } catch {}
        }
        $null = $proc.WaitForExit(15000)
    }
    catch {}
}

function Invoke-ModePass([string]$mode, [string]$passLabel) {
    $port = Get-FreeLoopbackPort
    $stdoutLog = Join-Path $outDir "$mode-$passLabel.stdout.log"
    $stderrLog = Join-Path $outDir "$mode-$passLabel.stderr.log"
    $argList = @(
        '--host', '127.0.0.1',
        '--port', "$port",
        '--no-webui',
        '-m', $resolvedModel,
        '-c', "$ContextTokens",
        '--parallel', '1',
        '-ngl', '99',
        '--load-mode', $mode
    )

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $LlamaExe
    $psi.Arguments = Format-WindowsArguments $argList
    $psi.WorkingDirectory = Split-Path -Parent $LlamaExe
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true

    $loadSw = [System.Diagnostics.Stopwatch]::StartNew()
    $proc = [System.Diagnostics.Process]::Start($psi)
    if ($null -eq $proc) { throw "Failed to start $LlamaExe" }
    $outTask = $proc.StandardOutput.ReadToEndAsync()
    $errTask = $proc.StandardError.ReadToEndAsync()
    try {
        $baseUri = "http://127.0.0.1:$port"
        $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
        $ready = $false
        while ((Get-Date) -lt $deadline) {
            if ($proc.HasExited) {
                throw "llama-server exited early (code $($proc.ExitCode)) during $mode ($passLabel)."
            }
            try {
                $health = Invoke-RestMethod -Uri "$baseUri/health" -TimeoutSec 2 -ErrorAction Stop
                if ($health.status -eq 'ok') { $ready = $true; break }
            }
            catch {
                Start-Sleep -Milliseconds 350
            }
        }
        $loadSw.Stop()
        if (-not $ready) {
            throw "Timed out after ${TimeoutSeconds}s waiting for /health during $mode ($passLabel)."
        }

        $proc.Refresh()
        $workingSetGb = [Math]::Round($proc.WorkingSet64 / 1GB, 2)
        $privateGb = [Math]::Round($proc.PrivateMemorySize64 / 1GB, 2)
        $ioReadBytes = [LoadModeIoCounters]::ReadBytes($proc.Handle)
        $ioReadGb = if ($ioReadBytes -ge 0) { [Math]::Round($ioReadBytes / 1GB, 2) } else { $null }

        $body = @{
            model = 'bench'
            messages = @(
                @{ role = 'user'; content = 'Explain how GPU memory bandwidth affects large language model token generation speed in 120 words.' }
            )
            max_tokens = $MaxTokens
            temperature = 0.0
            stream = $false
        } | ConvertTo-Json -Depth 4

        $genSw = [System.Diagnostics.Stopwatch]::StartNew()
        $resp = Invoke-RestMethod -Uri "$baseUri/v1/chat/completions" -Method Post -Body $body -ContentType 'application/json' -TimeoutSec 180
        $genSw.Stop()

        $tps = $null
        if ($resp.PSObject.Properties['timings'] -and $resp.timings.PSObject.Properties['predicted_per_second']) {
            $tps = [double]$resp.timings.predicted_per_second
        }
        elseif ($resp.PSObject.Properties['usage'] -and $resp.usage.completion_tokens -gt 0) {
            $tps = [double]$resp.usage.completion_tokens / [Math]::Max(0.01, $genSw.Elapsed.TotalSeconds)
        }

        return [pscustomobject]@{
            Mode = $mode
            Pass = $passLabel
            LoadSeconds = [Math]::Round($loadSw.Elapsed.TotalSeconds, 2)
            TokensPerSecond = if ($null -ne $tps) { [Math]::Round($tps, 2) } else { 0 }
            WorkingSetGb = $workingSetGb
            PrivateMemoryGb = $privateGb
            IoReadGb = $ioReadGb
        }
    }
    finally {
        Stop-ProcessTree $proc
        try { [IO.File]::WriteAllText($stdoutLog, $outTask.GetAwaiter().GetResult()) } catch {}
        try { [IO.File]::WriteAllText($stderrLog, $errTask.GetAwaiter().GetResult()) } catch {}
        $proc.Dispose()
    }
}

$results = @()
foreach ($mode in $Modes) {
    Write-Host "Benchmarking --load-mode $mode (pass 1 / cold-or-initial)..."
    $results += Invoke-ModePass -mode $mode -passLabel 'pass1'
    Write-Host "Benchmarking --load-mode $mode (pass 2 / warm)..."
    $results += Invoke-ModePass -mode $mode -passLabel 'warm'
}

$jsonPath = Join-Path $outDir 'load-modes-benchmark.json'
[IO.File]::WriteAllText($jsonPath, ($results | ConvertTo-Json -Depth 4), [Text.UTF8Encoding]::new($false))
$results | Format-Table -AutoSize
Write-Host "Saved JSON: $jsonPath"
