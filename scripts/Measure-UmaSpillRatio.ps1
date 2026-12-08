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
  Number of GPU layers for the forced partial-spill run (default 16). Ignored when -SpillCpuMoeLayers > 0.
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
    [int]$SpillGpuLayers = 16,
    [int]$SpillCpuMoeLayers = 0,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $LlamaExe) {
    $LlamaExe = Join-Path $repoRoot 'engine\vulkan\llama-server.exe'
}

if ($DryRun) {
    $hasExe = Test-Path -LiteralPath $LlamaExe
    Write-Host ("DryRun OK: LlamaExe={0} Exists={1} ContextTokens={2} MaxTokens={3} SpillGpuLayers={4}" -f $LlamaExe, $hasExe, $ContextTokens, $MaxTokens, $SpillGpuLayers)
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
    $args = @(
        '--host', '127.0.0.1',
        '--port', "$port",
        '--no-webui',
        '-m', $resolvedModel,
        '-c', "$ContextTokens",
        '--parallel', '1'
    ) + $extraArgs

    $psi = [System.Diagnostics.ProcessStartInfo]::new($LlamaExe)
    foreach ($a in $args) { $psi.ArgumentList.Add([string]$a) }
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
        if (-not $proc.HasExited) {
            try { $proc.Kill($true) } catch {}
            $null = $proc.WaitForExit(5000)
        }
        try { [IO.File]::WriteAllText($stdoutLog, $outTask.GetAwaiter().GetResult()) } catch {}
        try { [IO.File]::WriteAllText($stderrLog, $errTask.GetAwaiter().GetResult()) } catch {}
        $proc.Dispose()
    }
}

Write-Host "Benchmarking all-in-heap1 (-ngl 99 --load-mode none)..."
$heap1 = Invoke-LlamaBenchmarkRun -label 'heap1' -extraArgs @('-ngl', '99', '--load-mode', 'none')

$spillArgs = if ($SpillCpuMoeLayers -gt 0) {
    @('-ngl', '99', '--n-cpu-moe', "$SpillCpuMoeLayers", '--load-mode', 'mmap')
}
else {
    @('-ngl', "$SpillGpuLayers", '--load-mode', 'mmap')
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
