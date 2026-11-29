<#
.SYNOPSIS
  Times image upscaling with the installed upscale helper (portal-upscale.exe), to calibrate the host's estimates.
.DESCRIPTION
  Starts the helper, loads one model, and upscales one PNG picture -Runs times, recording for each run the helper's own
  time, the wall time, the output size, the tiles per second and the helper's peak memory. The helper reads the model
  and the picture and writes new files only. Everything this script writes goes to a new folder under %TEMP% (outputs,
  results.json and results.txt); the model and the input picture are only read.
.PARAMETER Model
  An ONNX upscale model file (for example a Real-ESRGAN x4 file).
.PARAMETER Image
  A PNG picture to upscale. Try about 512x512 for the first run; larger pictures take proportionally longer.
.PARAMETER Helper
  The helper program. Default: engine\upscale\portal-upscale.exe in this repository (scripts\build-upscale.ps1 makes it).
.PARAMETER Device
  cpu, dml (the default graphics adapter) or dml:N (adapter number N).
.PARAMETER Tile
  Tile size in pixels (default 256). Smaller tiles use less memory.
.PARAMETER Overlap
  Tile overlap in pixels (default 16).
.PARAMETER Runs
  Runs per measurement (default 3; the first one includes loading and warm-up, so look at the later ones).
.PARAMETER TimeoutSeconds
  Give up on one run after this long (default 1800).
.EXAMPLE
  .\scripts\measure-upscale.ps1 -Model D:\models\realesrgan-x4.onnx -Image D:\pics\test-512.png -Device dml
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Model,
    [Parameter(Mandatory)][string]$Image,
    [string]$Helper,
    [string]$Device = 'dml',
    [int]$Tile = 256,
    [int]$Overlap = 16,
    [int]$Runs = 3,
    [int]$TimeoutSeconds = 1800
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot

if (-not $Helper) { $Helper = Join-Path $repoRoot 'engine\upscale\portal-upscale.exe' }
if (-not (Test-Path -LiteralPath $Helper -PathType Leaf)) { throw 'No upscale helper found. Run scripts\build-upscale.ps1 or pass -Helper.' }
if (-not (Test-Path -LiteralPath $Model -PathType Leaf)) { throw "Model not found: $Model" }
if (-not (Test-Path -LiteralPath $Image -PathType Leaf)) { throw "Picture not found: $Image" }
if ($Runs -lt 1) { throw '-Runs must be at least 1.' }
$Model = (Resolve-Path -LiteralPath $Model).Path
$Image = (Resolve-Path -LiteralPath $Image).Path

# A new folder for this measurement: nothing that exists is ever written to.
$out = Join-Path ([IO.Path]::GetTempPath()) ('portalaihost-measure-upscale-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 6))
New-Item -ItemType Directory -Path $out | Out-Null

$psi = [Diagnostics.ProcessStartInfo]::new($Helper)
$psi.UseShellExecute = $false
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.CreateNoWindow = $true
$psi.WorkingDirectory = $out
$proc = [Diagnostics.Process]::Start($psi)
$null = $proc.StandardError.ReadToEndAsync()

function Send-Request([hashtable]$request) {
    $proc.StandardInput.WriteLine(($request | ConvertTo-Json -Compress))
    $proc.StandardInput.Flush()
}

# Reads reply lines until one of the wanted events arrives; progress lines are counted, an error line throws.
function Read-Until([string[]]$events, [int]$seconds) {
    $limit = [Diagnostics.Stopwatch]::StartNew()
    $tiles = 0
    while ($limit.Elapsed.TotalSeconds -lt $seconds) {
        $task = $proc.StandardOutput.ReadLineAsync()
        while (-not $task.Wait(500)) {
            if ($limit.Elapsed.TotalSeconds -ge $seconds) { throw 'The helper did not answer in time.' }
        }
        $line = $task.Result
        if ($null -eq $line) { throw 'The helper ended unexpectedly.' }
        $msg = $line | ConvertFrom-Json
        if ($msg.event -eq 'error') { throw "The helper reported an error: $($msg.message)" }
        if ($msg.event -eq 'progress') { $tiles = [int]$msg.tilesTotal }
        if ($events -contains $msg.event) { return [pscustomobject]@{ Message = $msg; Tiles = $tiles } }
    }
    throw 'The helper did not answer in time.'
}

$results = @()
$device = $null
try {
    $null = Read-Until @('ready') 60
    Send-Request @{ op = 'load'; id = 'load'; model = $Model; device = $Device; tile = $Tile; overlap = $Overlap }
    $loaded = (Read-Until @('loaded') 300).Message
    $device = [string]$loaded.device
    Write-Host ("Loaded {0} on {1} (x{2})" -f (Split-Path -Leaf $Model), $device, $loaded.scale)

    for ($run = 1; $run -le $Runs; $run++) {
        Write-Host "Run ${run}: upscaling"
        $watch = [Diagnostics.Stopwatch]::StartNew()
        Send-Request @{ op = 'upscale'; id = "run$run"; input = $Image; outputDir = $out; name = "run$run" }
        $done = Read-Until @('done') $TimeoutSeconds
        $watch.Stop()
        $m = $done.Message
        $helperSeconds = [double]$m.seconds
        $results += [pscustomobject]@{
            run = $run; device = $device; tile = $Tile; output_width = [int]$m.width; output_height = [int]$m.height
            tiles = $done.Tiles; helper_seconds = [Math]::Round($helperSeconds, 2); wall_seconds = [Math]::Round($watch.Elapsed.TotalSeconds, 2)
            tiles_per_second = if ($helperSeconds -gt 0 -and $done.Tiles -gt 0) { [Math]::Round($done.Tiles / $helperSeconds, 2) } else { $null }
            peak_working_set_bytes = if ($m.peakWorkingSetBytes) { [long]$m.peakWorkingSetBytes } else { $null }
            peak_commit_bytes = if ($m.peakCommitBytes) { [long]$m.peakCommitBytes } else { $null }
        }
    }
    Send-Request @{ op = 'quit' }
}
finally {
    try { $proc.StandardInput.Close() } catch { }
    if (-not $proc.WaitForExit(5000)) {
        # Only the helper this script started.
        try { $proc.Kill() } catch { }
    }
}

$info = [pscustomobject]@{
    when = (Get-Date).ToString('s'); machine_cpu = (Get-CimInstance Win32_Processor | Select-Object -First 1 -ExpandProperty Name)
    gpus = @(Get-CimInstance Win32_VideoController | ForEach-Object { $_.Name })
    model = Split-Path -Leaf $Model; image = Split-Path -Leaf $Image; device = $device; tile = $Tile; overlap = $Overlap
    results = $results
}
$info | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $out 'results.json')
$results | Format-Table run, device, tile, output_width, output_height, tiles, helper_seconds, wall_seconds, tiles_per_second, peak_working_set_bytes -AutoSize |
    Out-String -Width 200 | Set-Content -LiteralPath (Join-Path $out 'results.txt')
Get-Content -LiteralPath (Join-Path $out 'results.txt')
Write-Host "Results: $(Join-Path $out 'results.json')"
