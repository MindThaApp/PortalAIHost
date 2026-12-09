<#
.SYNOPSIS
  Benchmarks UMA token generation speed all-in-heap1 (DEVICE_LOCAL) vs forced partial spill into heap0 (shared RAM).
.DESCRIPTION
  Runs two short llama-server completions against the same GGUF model on 127.0.0.1:
    1. All-in-heap1: -ngl 99 --load-mode none (all model weights pinned in DEVICE_LOCAL heap1)
    2. Forced spill: -ngl <SpillGpuLayers> --load-mode mmap (or -ncmoe for MoE) so part runs from host/shared heap0
  Computes the slowdown ratio (heap1 tok/s / spill tok/s), classifies it for Portal AI Host's UMA speed factor:
    - > 1.5x  -> "about N× slower" (Warning)
    - <= 1.5x -> "may be slightly slower" (Warning)
    - < 10%   -> info note only
  Everything written goes to a temporary folder under %TEMP%; the model file is only read and any child process is
  stopped in finally.
.PARAMETER ModelPath
  Path to a GGUF chat model that fits inside heap1 for the baseline run.
.PARAMETER LlamaExe
  Path to llama-server.exe. Defaults to engine\vulkan\llama-server.exe in this repository.
.PARAMETER ContextTokens
  Context size for both runs (default 8192).
.PARAMETER MaxTokens
  Number of tokens to generate per measured request (default 128).
.PARAMETER SpillGpuLayers
  Number of GPU layers for the forced partial-spill run. 0 (default) auto-picks a safe partial spill (~85-88% of layers on GPU, clamped below available host RAM).
.PARAMETER SpillFraction
  Fraction of model layers kept on GPU when -SpillGpuLayers is 0 (default 0.875, e.g. 42 of 48 layers).
.PARAMETER SpillCpuMoeLayers
  Optional --n-cpu-moe N for MoE models instead of reducing -ngl.
.PARAMETER DryRun
  Validate arguments and executable resolution without launching llama-server.
#>
[CmdletBinding()]
param(
    [string]$ModelPath = '',
    [string]$LlamaExe = '',
    [int]$ContextTokens = 8192,
    [int]$MaxTokens = 128,
    [int]$SpillGpuLayers = 0,
    [double]$SpillFraction = 0.875,
    [int]$SpillCpuMoeLayers = 0,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
if ($SpillFraction -lt 0.5 -or $SpillFraction -ge 1.0) {
    throw "SpillFraction must be in [0.5, 1.0), got $SpillFraction."
}

$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $LlamaExe) {
    $LlamaExe = Join-Path $repoRoot 'engine\vulkan\llama-server.exe'
}

if ($DryRun) {
    $hasExe = Test-Path -LiteralPath $LlamaExe
    $nglLabel = if ($SpillGpuLayers -gt 0) { "$SpillGpuLayers" } else { "auto($SpillFraction)" }
    Write-Host ("DryRun OK: LlamaExe={0} Exists={1} ContextTokens={2} MaxTokens={3} SpillGpuLayers={4} SpillFraction={5}" -f $LlamaExe, $hasExe, $ContextTokens, $MaxTokens, $nglLabel, $SpillFraction)
    return
}

if ([string]::IsNullOrWhiteSpace($ModelPath) -or -not (Test-Path -LiteralPath $ModelPath -PathType Leaf)) {
    throw "Give an existing GGUF file via -ModelPath."
}
if (-not (Test-Path -LiteralPath $LlamaExe -PathType Leaf)) {
    throw "llama-server.exe not found at $LlamaExe. Pass -LlamaExe or run scripts\fetch-engine.ps1."
}

$resolvedModel = (Resolve-Path -LiteralPath $ModelPath).Path
$outDir = Join-Path ([IO.Path]::GetTempPath()) ('portalaihost-uma-spill-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 6))
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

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

function Read-GgufString([System.IO.BinaryReader]$br) {
    $len = $br.ReadUInt64()
    if ($len -gt 1048576) { throw "Unexpected GGUF string length $len" }
    $bytes = $br.ReadBytes([int]$len)
    return [System.Text.Encoding]::UTF8.GetString($bytes)
}

function Skip-GgufValue([System.IO.BinaryReader]$br, [int]$vtype) {
    switch ($vtype) {
        0 { $null = $br.ReadByte(); return $null }
        1 { $null = $br.ReadSByte(); return $null }
        2 { $null = $br.ReadUInt16(); return $null }
        3 { $null = $br.ReadInt16(); return $null }
        4 { return [int64]$br.ReadUInt32() }
        5 { return [int64]$br.ReadInt32() }
        6 { $null = $br.ReadSingle(); return $null }
        7 { $null = $br.ReadByte(); return $null }
        8 { $null = Read-GgufString $br; return $null }
        9 {
            $elemType = [int]$br.ReadUInt32()
            $count = [uint64]$br.ReadUInt64()
            for ([uint64]$i = 0; $i -lt $count; $i++) {
                $null = Skip-GgufValue $br $elemType
            }
            return $null
        }
        10 { return [int64]$br.ReadUInt64() }
        11 { return [int64]$br.ReadInt64() }
        12 { $null = $br.ReadDouble(); return $null }
        default { throw "Unknown GGUF value type $vtype" }
    }
}

function Get-GgufBlockCount([string]$path) {
    try {
        $fs = [System.IO.File]::OpenRead($path)
        $br = New-Object System.IO.BinaryReader($fs)
        try {
            $magic = $br.ReadBytes(4)
            if ([System.Text.Encoding]::ASCII.GetString($magic) -ne 'GGUF') { return 0 }
            $version = $br.ReadUInt32()
            if ($version -lt 2 -or $version -gt 3) { return 0 }
            $null = $br.ReadUInt64() # tensor_count
            $kvCount = $br.ReadUInt64()
            for ([uint64]$i = 0; $i -lt $kvCount; $i++) {
                $key = Read-GgufString $br
                $vtype = [int]$br.ReadUInt32()
                $val = Skip-GgufValue $br $vtype
                if ($key -like '*.block_count' -and $null -ne $val -and $val -gt 0) {
                    return [int]$val
                }
            }
        }
        finally {
            $br.Dispose()
            $fs.Dispose()
        }
    }
    catch {}
    return 0
}

function Get-SplitGgufTotalBytes([string]$path) {
    $name = [System.IO.Path]::GetFileName($path)
    if ($name -match '^(.+)-(\d{5})-of-(\d{5})\.gguf$') {
        $prefix = $Matches[1]
        $dir = [System.IO.Path]::GetDirectoryName($path)
        $parts = @(Get-ChildItem -LiteralPath $dir -File -Filter "$prefix-*-of-$($Matches[3]).gguf" -ErrorAction SilentlyContinue)
        if ($parts.Count -gt 0) {
            return [int64](($parts | Measure-Object -Property Length -Sum).Sum)
        }
    }
    return [int64](Get-Item -LiteralPath $path).Length
}

function Resolve-SafeSpillGpuLayers([string]$modelPath, [double]$fraction) {
    $layers = Get-GgufBlockCount $modelPath
    if ($layers -le 1) { $layers = 48 }
    $ngl = [int][Math]::Round($layers * $fraction)
    $ngl = [Math]::Max(1, [Math]::Min($layers - 1, $ngl))

    $totalBytes = Get-SplitGgufTotalBytes $modelPath
    try {
        $os = Get-CimInstance -ClassName Win32_OperatingSystem -ErrorAction Stop
        $availRamBytes = [double]$os.FreePhysicalMemory * 1024.0
        $totalRamBytes = [double]$os.TotalVisibleMemorySize * 1024.0
        $maxSafeSpill = [Math]::Min($availRamBytes * 0.65, $totalRamBytes * 0.45)
        if ($maxSafeSpill -gt 0 -and $totalBytes -gt 0) {
            while ($ngl -lt ($layers - 1)) {
                $spillBytes = [double]$totalBytes * (1.0 - ($ngl / [double]$layers))
                if ($spillBytes -le $maxSafeSpill) { break }
                $ngl++
            }
        }
    }
    catch {}

    return [pscustomobject]@{
        GpuLayers = $ngl
        TotalLayers = $layers
        EstimatedSpillGb = [Math]::Round(($totalBytes * (1.0 - ($ngl / [double]$layers))) / 1GB, 2)
    }
}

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

function Invoke-LlamaBenchmarkRun([string]$label, [string[]]$extraArgs) {
    $port = Get-FreeLoopbackPort
    $stdoutLog = Join-Path $outDir "$label.stdout.log"
    $stderrLog = Join-Path $outDir "$label.stderr.log"
    $argList = @(
        '--host', '127.0.0.1',
        '--port', "$port",
        '--no-webui',
        '-m', $resolvedModel,
        '-c', "$ContextTokens",
        '--parallel', '1'
    ) + $extraArgs

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $LlamaExe
    $psi.Arguments = Format-WindowsArguments $argList
    $psi.WorkingDirectory = Split-Path -Parent $LlamaExe
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true

    $proc = [System.Diagnostics.Process]::Start($psi)
    if ($null -eq $proc) { throw "Failed to start $LlamaExe" }
    $outTask = $proc.StandardOutput.ReadToEndAsync()
    $errTask = $proc.StandardError.ReadToEndAsync()
    try {
        $baseUri = "http://127.0.0.1:$port"
        $deadline = (Get-Date).AddSeconds(120)
        $ready = $false
        while ((Get-Date) -lt $deadline) {
            if ($proc.HasExited) {
                throw "llama-server exited early (code $($proc.ExitCode)) during $label."
            }
            try {
                $health = Invoke-RestMethod -Uri "$baseUri/health" -TimeoutSec 2 -ErrorAction Stop
                if ($health.status -eq 'ok') { $ready = $true; break }
            }
            catch {
                Start-Sleep -Milliseconds 500
            }
        }
        if (-not $ready) { throw "Timed out waiting for llama-server /health on port $port ($label)." }

        $body = @{
            model = 'bench'
            messages = @(
                @{ role = 'user'; content = 'Write a detailed 150-word technical explanation of how CPU and GPU memory caching improves matrix multiplication throughput.' }
            )
            max_tokens = $MaxTokens
            temperature = 0.0
            stream = $false
        } | ConvertTo-Json -Depth 4

        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $resp = Invoke-RestMethod -Uri "$baseUri/v1/chat/completions" -Method Post -Body $body -ContentType 'application/json' -TimeoutSec 180
        $sw.Stop()

        $tps = $null
        if ($resp.PSObject.Properties['timings'] -and $resp.timings.PSObject.Properties['predicted_per_second']) {
            $tps = [double]$resp.timings.predicted_per_second
        }
        elseif ($resp.PSObject.Properties['usage'] -and $resp.usage.completion_tokens -gt 0) {
            $tps = [double]$resp.usage.completion_tokens / [Math]::Max(0.01, $sw.Elapsed.TotalSeconds)
        }
        if ($null -eq $tps -or $tps -le 0) {
            throw "Could not determine tokens/s from $label response."
        }

        return [pscustomobject]@{
            Label = $label
            TokensPerSecond = [Math]::Round($tps, 2)
            ElapsedSeconds = [Math]::Round($sw.Elapsed.TotalSeconds, 2)
        }
    }
    finally {
        Stop-ProcessTree $proc
        try { [IO.File]::WriteAllText($stdoutLog, $outTask.GetAwaiter().GetResult()) } catch {}
        try { [IO.File]::WriteAllText($stderrLog, $errTask.GetAwaiter().GetResult()) } catch {}
        $proc.Dispose()
    }
}

Write-Host "Benchmarking all-in-heap1 (-ngl 99 --load-mode none)..."
$heap1 = Invoke-LlamaBenchmarkRun -label 'heap1' -extraArgs @('-ngl', '99', '--load-mode', 'none')

if ($SpillCpuMoeLayers -gt 0) {
    $spillArgs = @('-ngl', '99', '--n-cpu-moe', "$SpillCpuMoeLayers", '--load-mode', 'mmap')
}
else {
    $effectiveNgl = $SpillGpuLayers
    if ($effectiveNgl -le 0) {
        $picked = Resolve-SafeSpillGpuLayers -modelPath $resolvedModel -fraction $SpillFraction
        $effectiveNgl = $picked.GpuLayers
        Write-Host ("Auto-selected safe partial spill: -ngl {0}/{1} (~{2} GB off DEVICE_LOCAL)" -f $effectiveNgl, $picked.TotalLayers, $picked.EstimatedSpillGb)
    }
    $spillArgs = @('-ngl', "$effectiveNgl", '--load-mode', 'mmap')
}
Write-Host ("Benchmarking forced partial spill ({0})..." -f ($spillArgs -join ' '))
$spill = Invoke-LlamaBenchmarkRun -label 'spill' -extraArgs $spillArgs

$ratio = [Math]::Round($heap1.TokensPerSecond / [Math]::Max(0.01, $spill.TokensPerSecond), 2)
$classification = if ($ratio -gt 1.5) {
    "about ${ratio}x slower (Warning)"
}
elseif ($ratio -ge 1.10) {
    "may be slightly slower (Warning)"
}
else {
    "< 10% difference (Info note only)"
}

$summary = [ordered]@{
    model = $resolvedModel
    context_tokens = $ContextTokens
    max_tokens = $MaxTokens
    heap1_tok_s = $heap1.TokensPerSecond
    spill_tok_s = $spill.TokensPerSecond
    uma_spill_slowdown_factor = $ratio
    classification = $classification
}
$jsonPath = Join-Path $outDir 'uma-spill-ratio.json'
[IO.File]::WriteAllText($jsonPath, ($summary | ConvertTo-Json -Depth 4), [Text.UTF8Encoding]::new($false))

Write-Host ""
Write-Host ("heap1 tok/s : {0}" -f $heap1.TokensPerSecond)
Write-Host ("spill tok/s : {0}" -f $spill.TokensPerSecond)
Write-Host ("Slowdown    : {0}x -> {1}" -f $ratio, $classification)
Write-Host ("Saved JSON  : {0}" -f $jsonPath)
Write-Host ("Set HostSettings.UmaSpillSlowdownFactor = {0}" -f $ratio)
