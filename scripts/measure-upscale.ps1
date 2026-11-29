<#
.SYNOPSIS
  Times image upscaling with the portal-upscale helper, to calibrate the host's estimates.
.DESCRIPTION
  Starts the helper (portal-upscale.exe), loads an ONNX model on each requested device (cpu, dml) and upscales a
  test PNG a few times. Records wall time, helper-reported time, output size and the first run separately from the
  warm runs, then writes results.json and results.txt. A device that fails to load is recorded as failed, not fatal.
  Everything this script writes goes to a new folder under %TEMP%; the model and the input image are only read.
.PARAMETER Model
  The ONNX upscale model file (for example a Real-ESRGAN x4 file).
.PARAMETER Image
  A PNG to upscale. Default: a 512x512 test picture drawn by this script.
.PARAMETER Helper
  portal-upscale.exe. Default: engine\upscale\portal-upscale.exe in this repository (see scripts\build-upscale.ps1).
.PARAMETER Devices
  Devices to test: cpu, dml or dml:N (default cpu and dml).
.PARAMETER Runs
  Runs per device (default 3; the first includes warm-up and is left out of the median).
.PARAMETER Tile
  Tile edge in pixels (default 256). Overlap is 16.
.EXAMPLE
  .\scripts\measure-upscale.ps1 -Model D:\models\realesrgan-x4.onnx -Devices cpu,dml -Runs 3
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Model,
    [string]$Image,
    [string]$Helper,
    [string[]]$Devices = @('cpu', 'dml'),
    [int]$Runs = 3,
    [int]$Tile = 256,
    [int]$TimeoutSeconds = 600
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot

if (-not $Helper) { $Helper = Join-Path $repoRoot 'engine\upscale\portal-upscale.exe' }
if (-not (Test-Path -LiteralPath $Helper -PathType Leaf)) { throw 'portal-upscale.exe not found. Run scripts\build-upscale.ps1 or pass -Helper.' }
if (-not (Test-Path -LiteralPath $Model -PathType Leaf)) { throw "Model not found: $Model" }
$Model = (Resolve-Path -LiteralPath $Model).Path

# A new folder for this measurement: nothing that exists is ever written to.
$out = Join-Path ([IO.Path]::GetTempPath()) ('portalaihost-measure-upscale-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 6))
New-Item -ItemType Directory -Path $out | Out-Null
$outImages = Join-Path $out 'images'
New-Item -ItemType Directory -Path $outImages | Out-Null

if ($Image) {
    if (-not (Test-Path -LiteralPath $Image -PathType Leaf)) { throw "Image not found: $Image" }
    $Image = (Resolve-Path -LiteralPath $Image).Path
}
else {
    Add-Type -AssemblyName System.Drawing
    $Image = Join-Path $out 'test-512.png'
    $bmp = [System.Drawing.Bitmap]::new(512, 512)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $brush = [System.Drawing.Drawing2D.LinearGradientBrush]::new([System.Drawing.Point]::new(0, 0), [System.Drawing.Point]::new(512, 512),
        [System.Drawing.Color]::FromArgb(255, 30, 90, 200), [System.Drawing.Color]::FromArgb(255, 250, 170, 60))
    $g.FillRectangle($brush, 0, 0, 512, 512)
    $pen = [System.Drawing.Pens]::White
    for ($i = 0; $i -lt 512; $i += 32) { $g.DrawLine($pen, $i, 0, 512 - $i, 511) }
    $g.Dispose(); $brush.Dispose()
    $bmp.Save($Image, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}

function Start-UpscaleHelper {
    $psi = [Diagnostics.ProcessStartInfo]::new($Helper)
    $psi.UseShellExecute = $false
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.CreateNoWindow = $true
    [Diagnostics.Process]::Start($psi)
}

# Sends one request line and reads reply lines until 'done', 'loaded' or 'error' (progress lines are skipped).
function Send-UpscaleRequest($proc, [hashtable]$req) {
    $proc.StandardInput.WriteLine(($req | ConvertTo-Json -Compress))
    $proc.StandardInput.Flush()
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        $task = $proc.StandardOutput.ReadLineAsync()
        if (-not $task.Wait([TimeSpan]::FromSeconds($TimeoutSeconds))) { break }
        if ($null -eq $task.Result) { return [pscustomobject]@{ event = 'error'; message = 'The helper ended.' } }
        $msg = $task.Result | ConvertFrom-Json
        if ($msg.event -in 'done', 'loaded', 'error') { return $msg }
    }
    [pscustomobject]@{ event = 'error'; message = 'Timed out.' }
}

$results = @()
foreach ($device in $Devices) {
    $proc = Start-UpscaleHelper
    try {
        $null = $proc.StandardOutput.ReadLine() # the "ready" line
        Write-Host "Loading on $device ..."
        $loadWatch = [Diagnostics.Stopwatch]::StartNew()
        $loaded = Send-UpscaleRequest $proc @{ op = 'load'; id = 'l'; model = $Model; device = $device; tile = $Tile; overlap = 16 }
        $loadWatch.Stop()
        if ($loaded.event -ne 'loaded') {
            Write-Host "  failed: $($loaded.message)"
            $results += [ordered]@{ device = $device; ok = $false; error = [string]$loaded.message }
            continue
        }
        $runList = @()
        for ($run = 1; $run -le $Runs; $run++) {
            $w = [Diagnostics.Stopwatch]::StartNew()
            $done = Send-UpscaleRequest $proc @{ op = 'upscale'; id = "r$run"; input = $Image; outputDir = $outImages; name = "$device-run$run" }
            $w.Stop()
            if ($done.event -ne 'done') {
                Write-Host "  run $run failed: $($done.message)"
                $runList += [ordered]@{ run = $run; ok = $false; error = [string]$done.message }
                break
            }
            Write-Host ("  run {0}: {1:N2} s wall, {2:N2} s helper, {3}x{4}" -f $run, $w.Elapsed.TotalSeconds, $done.seconds, $done.width, $done.height)
            $runList += [ordered]@{ run = $run; ok = $true; wallSeconds = [math]::Round($w.Elapsed.TotalSeconds, 3); helperSeconds = $done.seconds
                width = $done.width; height = $done.height }
        }
        $good = @($runList | Where-Object { $_.ok })
        $warm = @($good | Select-Object -Skip 1)
        $median = $null
        if ($warm.Count -gt 0) { $median = ($warm | Sort-Object helperSeconds)[[int][math]::Floor($warm.Count / 2)].helperSeconds }
        $results += [ordered]@{ device = [string]$loaded.device; requested = $device; ok = ($good.Count -gt 0); fallback = [string]$loaded.fallback
            loadSeconds = [math]::Round($loadWatch.Elapsed.TotalSeconds, 3); scale = $loaded.scale; tile = $Tile
            medianWarmSeconds = $median; runs = $runList }
    }
    finally {
        try { $proc.StandardInput.WriteLine('{"op":"quit"}'); $proc.StandardInput.Close() } catch { }
        if (-not $proc.WaitForExit(5000)) { try { $proc.Kill() } catch { } }
    }
}

$summary = [ordered]@{ when = (Get-Date).ToString('o'); model = (Split-Path -Leaf $Model); image = (Split-Path -Leaf $Image); results = $results }
$summary | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $out 'results.json') -Encoding UTF8
$lines = foreach ($r in $results) {
    if ($r.ok) {
        $fb = ''
        if ($r.fallback) { $fb = " (fell back: $($r.fallback))" }
        "{0}: load {1:N1} s, median warm run {2} s{3}" -f $r.device, $r.loadSeconds, $r.medianWarmSeconds, $fb
    }
    else { "{0}: failed ({1})" -f $r.device, $r.error }
}
$lines | Set-Content -LiteralPath (Join-Path $out 'results.txt') -Encoding UTF8
Write-Host ''
$lines | ForEach-Object { Write-Host $_ }
Write-Host "Results: $out"
