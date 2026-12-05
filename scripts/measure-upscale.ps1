<#
.SYNOPSIS
  Measures image upscaling throughput (ms/MP and MP/s) with portal-upscale.exe against local PNG inputs.
.DESCRIPTION
  Starts portal-upscale.exe, loads the specified ONNX upscaler model, runs each local PNG input for the requested
  number of iterations over the helper's JSON-line pipe protocol, and records load time, per-run wall time,
  milliseconds per output megapixel (ms/MP), output megapixels per second (MP/s), and peak working set memory.

  Input files and model files are read only. Every output image, log, results.json and results.txt is written to a
  fresh unique folder under %TEMP%.
.PARAMETER Model
  Path to the local ONNX upscaler model file (required).
.PARAMETER InputPath
  One or more local PNG files to upscale (required).
.PARAMETER HelperExe
  Path to portal-upscale.exe. Defaults to engine\upscale\portal-upscale.exe in this repository.
.PARAMETER Device
  Execution device passed to the helper: dml (default), dml:N, or cpu.
.PARAMETER Scale
  Output scale factor (2, 3, or 4). Pass 0 to use the model's native scale.
.PARAMETER Tile
  Tile size in input pixels (default 256).
.PARAMETER Overlap
  Tile overlap in input pixels (default 16).
.PARAMETER Threads
  Processor thread count for CPU execution (0 lets the runtime choose).
.PARAMETER Runs
  Number of runs per input image (default 2; run 1 includes warm-up).
.PARAMETER PrintProtocol
  Print the JSON protocol lines exchanged with portal-upscale.exe.
.EXAMPLE
  .\scripts\measure-upscale.ps1 -Model D:\models\realesr-general-x4v3.onnx -InputPath D:\samples\photo.png -Device dml -Runs 3
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Model,

    [Parameter(Mandatory = $true)]
    [string[]]$InputPath,

    [string]$HelperExe,
    [string]$Device = 'dml',
    [int]$Scale = 0,
    [int]$Tile = 256,
    [int]$Overlap = 16,
    [int]$Threads = 0,
    [int]$Runs = 2,
    [switch]$PrintProtocol
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot

function Resolve-ExistingFile([string]$path, [string]$label) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "$label not found: $path"
    }
    return (Resolve-Path -LiteralPath $path).Path
}

if (-not $HelperExe) {
    $candidates = @(
        (Join-Path $repoRoot 'engine\upscale\portal-upscale.exe'),
        (Join-Path $repoRoot 'src\Portal.AiHost.UpscaleHelper\bin\Release\net10.0\win-x64\publish\portal-upscale.exe'),
        (Join-Path $repoRoot 'src\Portal.AiHost.UpscaleHelper\bin\Debug\net10.0\portal-upscale.exe')
    )
    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            $HelperExe = $candidate
            break
        }
    }
}

if (-not $HelperExe -or -not (Test-Path -LiteralPath $HelperExe -PathType Leaf)) {
    throw 'No portal-upscale.exe found. Run scripts\build-upscale.ps1 or pass -HelperExe.'
}
if ($Runs -lt 1) { throw 'Runs must be at least 1.' }
if ($Tile -lt 32) { throw 'Tile must be at least 32.' }
if ($Overlap -lt 0 -or $Overlap -ge $Tile) { throw 'Overlap must be >= 0 and smaller than Tile.' }

$HelperExe = Resolve-ExistingFile $HelperExe 'Upscale helper'
$Model = Resolve-ExistingFile $Model 'ONNX model'
$resolvedInputs = @()
foreach ($item in $InputPath) {
    $resolvedInputs += Resolve-ExistingFile $item 'Input PNG'
}

# Fresh temp folder for outputs and results: existing files are never overwritten.
$outDir = Join-Path ([IO.Path]::GetTempPath()) ('portalaihost-measure-upscale-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 6))
New-Item -ItemType Directory -Path $outDir | Out-Null

function Read-JsonLine([IO.StreamReader]$reader) {
    $line = $reader.ReadLine()
    if ($null -eq $line) {
        throw 'portal-upscale.exe closed stdout unexpectedly.'
    }
    if ($PrintProtocol) { Write-Host "< $line" }
    return ($line | ConvertFrom-Json)
}

function Send-JsonLine([IO.StreamWriter]$writer, [hashtable]$payload) {
    $json = $payload | ConvertTo-Json -Compress -Depth 4
    if ($PrintProtocol) { Write-Host "> $json" }
    $writer.WriteLine($json)
    $writer.Flush()
}

$psi = [Diagnostics.ProcessStartInfo]::new($HelperExe)
$psi.UseShellExecute = $false
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.CreateNoWindow = $true
$psi.WorkingDirectory = Split-Path -Parent $HelperExe

$proc = [Diagnostics.Process]::Start($psi)
$stderrTask = $proc.StandardError.ReadToEndAsync()
$results = @()
$loadSeconds = $null
$resolvedDevice = $Device
$fallbackReason = $null
$nativeScale = $Scale
$peakWorkingSet = 0L

try {
    $ready = Read-JsonLine $proc.StandardOutput
    if ($ready.event -ne 'ready') {
        throw "Expected 'ready' event from helper, got '$($ready.event)'."
    }

    $loadReq = @{
        op = 'load'
        id = 'load'
        model = $Model
        device = $Device
        tile = $Tile
        overlap = $Overlap
    }
    if ($Threads -gt 0) { $loadReq['threads'] = $Threads }

    $loadWatch = [Diagnostics.Stopwatch]::StartNew()
    Send-JsonLine $proc.StandardInput $loadReq
    $loaded = Read-JsonLine $proc.StandardOutput
    $loadWatch.Stop()

    if ($loaded.event -eq 'error') {
        throw "Helper failed to load model: $($loaded.message)"
    }
    if ($loaded.event -ne 'loaded') {
        throw "Expected 'loaded' event from helper, got '$($loaded.event)'."
    }

    $loadSeconds = [Math]::Round($loadWatch.Elapsed.TotalSeconds, 3)
    $resolvedDevice = [string]$loaded.device
    $fallbackReason = if ($loaded.PSObject.Properties['fallback']) { [string]$loaded.fallback } else { $null }
    $nativeScale = [int]$loaded.scale
    $effectiveScale = if ($Scale -gt 0) { $Scale } else { $nativeScale }
    if ($loaded.PSObject.Properties['peakWorkingSetBytes']) {
        $peakWorkingSet = [Math]::Max($peakWorkingSet, [long]$loaded.peakWorkingSetBytes)
    }

    Write-Host ("Loaded {0} on {1} (native x{2}, running x{3}) in {4}s" -f (Split-Path -Leaf $Model), $resolvedDevice, $nativeScale, $effectiveScale, $loadSeconds)
    if ($fallbackReason) {
        Write-Warning "Device fallback: $fallbackReason"
    }

    $caseIndex = 0
    foreach ($inputFile in $resolvedInputs) {
        $caseIndex++
        $inputLeaf = Split-Path -Leaf $inputFile
        $stemBase = [IO.Path]::GetFileNameWithoutExtension($inputFile)

        for ($run = 1; $run -le $Runs; $run++) {
            $reqId = "c$caseIndex-r$run"
            $outName = "{0}-run{1}" -f $stemBase, $run
            $req = @{
                op = 'upscale'
                id = $reqId
                input = $inputFile
                outputDir = $outDir
                name = $outName
                scale = $effectiveScale
            }

            $watch = [Diagnostics.Stopwatch]::StartNew()
            Send-JsonLine $proc.StandardInput $req

            $done = $null
            while ($true) {
                $msg = Read-JsonLine $proc.StandardOutput
                if ($msg.event -eq 'progress') {
                    continue
                }
                if ($msg.event -eq 'error') {
                    throw "Upscale failed for $inputLeaf (run $run): $($msg.message)"
                }
                if ($msg.event -eq 'done') {
                    $done = $msg
                    break
                }
            }
            $watch.Stop()

            $outW = [int]$done.width
            $outH = [int]$done.height
            $outMp = ($outW * $outH) / 1000000.0
            $helperSec = if ($done.PSObject.Properties['seconds'] -and [double]$done.seconds -gt 0) { [double]$done.seconds } else { $watch.Elapsed.TotalSeconds }
            $msPerMp = if ($outMp -gt 0) { ($helperSec * 1000.0) / $outMp } else { 0.0 }
            $mpPerSec = if ($helperSec -gt 0) { $outMp / $helperSec } else { 0.0 }
            $runPeak = if ($done.PSObject.Properties['peakWorkingSetBytes']) { [long]$done.peakWorkingSetBytes } else { 0L }
            $peakWorkingSet = [Math]::Max($peakWorkingSet, $runPeak)

            $results += [pscustomobject]@{
                input = $inputLeaf
                run = $run
                scale = $effectiveScale
                output_width = $outW
                output_height = $outH
                output_megapixels = [Math]::Round($outMp, 3)
                seconds = [Math]::Round($helperSec, 3)
                wall_seconds = [Math]::Round($watch.Elapsed.TotalSeconds, 3)
                ms_per_mp = [Math]::Round($msPerMp, 2)
                mp_per_second = [Math]::Round($mpPerSec, 3)
                peak_working_set_bytes = $runPeak
                output = [string]$done.output
            }
        }
    }

    Send-JsonLine $proc.StandardInput @{ op = 'quit' }
    $null = $proc.WaitForExit(5000)
}
finally {
    if (-not $proc.HasExited) {
        try { $proc.Kill($true) } catch { }
    }
    $stderrText = ''
    try { $stderrText = $stderrTask.GetAwaiter().GetResult() } catch { }
    if ($stderrText) {
        Set-Content -LiteralPath (Join-Path $outDir 'helper-stderr.log') -Value $stderrText
    }
    $proc.Dispose()
}

$msValues = @($results | ForEach-Object { [double]$_.ms_per_mp } | Sort-Object)
$medianMsPerMp = if ($msValues.Count -eq 0) { $null }
    elseif (($msValues.Count % 2) -eq 1) { $msValues[[int]($msValues.Count / 2)] }
    else { [Math]::Round(($msValues[$msValues.Count / 2 - 1] + $msValues[$msValues.Count / 2]) / 2.0, 2) }
$avgMsPerMp = if ($msValues.Count -gt 0) { [Math]::Round(($msValues | Measure-Object -Average).Average, 2) } else { $null }
$avgMpPerSec = if ($avgMsPerMp -and $avgMsPerMp -gt 0) { [Math]::Round(1000.0 / $avgMsPerMp, 3) } else { $null }

$report = [pscustomobject]@{
    measured_at = (Get-Date).ToString('o')
    helper_exe = $HelperExe
    model = $Model
    computer = @{
        cpu = (Get-CimInstance Win32_Processor | Select-Object -First 1).Name
        ram_bytes = (Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory
        gpu = (Get-CimInstance Win32_VideoController | Select-Object -ExpandProperty Name) -join '; '
    }
    settings = @{
        requested_device = $Device
        resolved_device = $resolvedDevice
        fallback = $fallbackReason
        native_scale = $nativeScale
        scale = if ($Scale -gt 0) { $Scale } else { $nativeScale }
        tile = $Tile
        overlap = $Overlap
        threads = $Threads
        runs = $Runs
    }
    summary = @{
        load_seconds = $loadSeconds
        median_ms_per_mp = $medianMsPerMp
        average_ms_per_mp = $avgMsPerMp
        average_mp_per_second = $avgMpPerSec
        peak_working_set_bytes = $peakWorkingSet
    }
    results = $results
}

$jsonPath = Join-Path $outDir 'results.json'
$txtPath = Join-Path $outDir 'results.txt'
$report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $jsonPath
$results | Format-Table input, run, scale, output_width, output_height, seconds, ms_per_mp, mp_per_second, peak_working_set_bytes -AutoSize |
    Out-String -Width 200 | Set-Content -LiteralPath $txtPath
Get-Content -LiteralPath $txtPath
Write-Host ("Summary: median {0} ms/MP, average {1} ms/MP ({2} MP/s), load {3}s" -f $medianMsPerMp, $avgMsPerMp, $avgMpPerSec, $loadSeconds)
Write-Host "Results: $jsonPath"
