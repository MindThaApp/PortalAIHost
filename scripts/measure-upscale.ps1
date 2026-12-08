<#
.SYNOPSIS
  Measures image upscaling throughput (ms/MP and MP/s) with portal-upscale.exe against local or synthetic PNG inputs.
.DESCRIPTION
  Starts portal-upscale.exe, loads the specified ONNX upscaler model, runs each local PNG input (or a generated
  synthetic 8-bit RGB PNG in a fresh scratch folder when -InputPath is omitted) for the requested number of iterations
  over the helper's JSON-line pipe protocol (UpscaleSession), and records load time, per-run wall time, helper-reported
  seconds, milliseconds per output megapixel (ms/MP), output megapixels per second (MP/s), and peak working set memory.

  Input files and model files are read only. Every output image, log, results.json and results.txt is written to a
  fresh unique folder under %TEMP% (and optionally copied to -OutputJson). Existing files are never overwritten unless
  -Force is explicitly passed for -OutputJson.

  Pass -DryRun (or -SelfTest) to validate parameters against Portal.AiHost.UpscaleHelper rules, generate and verify a
  synthetic 8-bit RGB PNG test input in scratch temp, probe --version if portal-upscale.exe exists, and emit a
  structured dry-run JSON report without loading a model or running inference.
.PARAMETER Model
  Path to the local ONNX upscaler model file. Required unless -DryRun / -SelfTest is specified.
.PARAMETER InputPath
  One or more local 8-bit non-interlaced PNG files to upscale. If omitted, a synthetic RGB PNG is generated in %TEMP%.
.PARAMETER HelperExe
  Path to portal-upscale.exe. Defaults to engine\upscale\portal-upscale.exe (or build output) in this repository.
.PARAMETER Device
  Execution device passed to the helper: dml (default), dml:N, or cpu.
.PARAMETER Scale
  Output scale factor (2 or 4, matching Upscaler.Run: scale == model.Scale or scale * 2 == model.Scale). Pass 0 to use
  the model's native scale.
.PARAMETER Width
  Width in pixels of the synthetic test PNG when -InputPath is omitted (default 512).
.PARAMETER Height
  Height in pixels of the synthetic test PNG when -InputPath is omitted (default 512).
.PARAMETER Tile
  Tile size in input pixels (minimum 32 per Tiler.MinTile; default 256).
.PARAMETER Overlap
  Tile overlap in input pixels (0 <= Overlap and Overlap * 2 < Tile per Tiler.Plan; default 16).
.PARAMETER Threads
  Processor thread count for CPU execution (0 lets the runtime choose).
.PARAMETER Runs
  Number of runs per input image (default 2; run 1 includes warm-up).
.PARAMETER TimeoutSeconds
  Per-IPC-step timeout in seconds (default 120).
.PARAMETER OutputJson
  Optional path to write the structured JSON report. Must not already exist unless -Force is passed.
.PARAMETER Force
  Allow overwriting -OutputJson if it already exists. Never applies to input or model files.
.PARAMETER DryRun
  Validate parameters, generate and verify synthetic PNG input, check --version if the helper binary exists, and write
  a dry-run JSON report without loading a model or running inference. Alias: -SelfTest.
.PARAMETER PrintProtocol
  Print the JSON protocol lines exchanged with portal-upscale.exe.
.EXAMPLE
  .\scripts\measure-upscale.ps1 -DryRun
.EXAMPLE
  .\scripts\measure-upscale.ps1 -Model D:\models\realesr-general-x4v3.onnx -InputPath D:\samples\photo.png -Device dml -Runs 3
#>
[CmdletBinding()]
param(
    [Alias('ModelPath')]
    [string]$Model,

    [string[]]$InputPath = @(),

    [string]$HelperExe,
    [string]$Device = 'dml',
    [int]$Scale = 0,
    [int]$Width = 512,
    [int]$Height = 512,
    [int]$Tile = 256,
    [int]$Overlap = 16,
    [int]$Threads = 0,
    [int]$Runs = 2,
    [int]$TimeoutSeconds = 120,
    [string]$OutputJson,
    [switch]$Force,
    [Alias('SelfTest')]
    [switch]$DryRun,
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

function Write-BigEndianUInt32([IO.Stream]$stream, [uint32]$value) {
    $buf = [byte[]]@(
        [byte](($value -shr 24) -band 0xFF),
        [byte](($value -shr 16) -band 0xFF),
        [byte](($value -shr 8) -band 0xFF),
        [byte]($value -band 0xFF)
    )
    $stream.Write($buf, 0, 4)
}

function Get-Crc32([byte[]]$type, [byte[]]$body) {
    $crc = [uint32]0xFFFFFFFFL
    foreach ($arr in @($type, $body)) {
        foreach ($b in $arr) {
            $c = ($crc -bxor $b) -band 0xFFFFFFFFL
            for ($k = 0; $k -lt 8; $k++) {
                if (($c -band 1) -ne 0) {
                    $c = [uint32]0xEDB88320L -bxor ($c -shr 1)
                }
                else {
                    $c = $c -shr 1
                }
            }
            $crc = $c
        }
    }
    return ($crc -bxor [uint32]0xFFFFFFFFL)
}

function Write-PngChunk([IO.Stream]$stream, [string]$name, [byte[]]$body) {
    $type = [Text.Encoding]::ASCII.GetBytes($name)
    Write-BigEndianUInt32 $stream ([uint32]$body.Length)
    $stream.Write($type, 0, 4)
    if ($body.Length -gt 0) {
        $stream.Write($body, 0, $body.Length)
    }
    $crc = Get-Crc32 $type $body
    Write-BigEndianUInt32 $stream $crc
}

function New-SyntheticRgbPng([string]$path, [int]$w, [int]$h) {
    $stride = $w * 3
    $raw = New-Object byte[] (($stride + 1) * $h)
    $a = [uint32]1
    $b = [uint32]0
    $mod = [uint32]65521
    for ($y = 0; $y -lt $h; $y++) {
        $row = $y * ($stride + 1)
        $raw[$row] = 0 # Filter type None
        $a = ($a + 0) % $mod
        $b = ($b + $a) % $mod
        $gy = [byte](($y * 255) / [Math]::Max(1, $h - 1))
        for ($x = 0; $x -lt $w; $x++) {
            $gx = [byte](($x * 255) / [Math]::Max(1, $w - 1))
            $checker = if ((([int]($x / 16) + [int]($y / 16)) % 2) -eq 0) { [byte]200 } else { [byte]55 }
            $idx = $row + 1 + ($x * 3)
            $raw[$idx] = $gx
            $raw[$idx + 1] = $gy
            $raw[$idx + 2] = $checker
            $a = ($a + $gx) % $mod; $b = ($b + $a) % $mod
            $a = ($a + $gy) % $mod; $b = ($b + $a) % $mod
            $a = ($a + $checker) % $mod; $b = ($b + $a) % $mod
        }
    }
    $adler = (($b -shl 16) -bor $a)

    $zlib = New-Object IO.MemoryStream
    $zlib.WriteByte(0x78)
    $zlib.WriteByte(0x01)
    $deflate = New-Object IO.Compression.DeflateStream($zlib, [IO.Compression.CompressionMode]::Compress, $true)
    $deflate.Write($raw, 0, $raw.Length)
    $deflate.Dispose()
    Write-BigEndianUInt32 $zlib $adler
    $idatBody = $zlib.ToArray()
    $zlib.Dispose()

    $ihdr = New-Object byte[] 13
    $ihdrStream = New-Object IO.MemoryStream(,$ihdr)
    Write-BigEndianUInt32 $ihdrStream ([uint32]$w)
    Write-BigEndianUInt32 $ihdrStream ([uint32]$h)
    $ihdrStream.Dispose()
    $ihdr[8] = 8 # 8-bit
    $ihdr[9] = 2 # RGB

    $fs = [IO.File]::Open($path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $sig = [byte[]]@(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)
        $fs.Write($sig, 0, 8)
        Write-PngChunk $fs 'IHDR' $ihdr
        Write-PngChunk $fs 'IDAT' $idatBody
        Write-PngChunk $fs 'IEND' ([byte[]]@())
    }
    finally {
        $fs.Dispose()
    }
}

function Read-PngDimensions([string]$path) {
    $bytes = [IO.File]::ReadAllBytes($path)
    if ($bytes.Length -lt 33 -or
        $bytes[0] -ne 0x89 -or $bytes[1] -ne 0x50 -or $bytes[2] -ne 0x4E -or $bytes[3] -ne 0x47 -or
        $bytes[4] -ne 0x0D -or $bytes[5] -ne 0x0A -or $bytes[6] -ne 0x1A -or $bytes[7] -ne 0x0A) {
        throw "Input is not a PNG file: $path"
    }
    if ($bytes[12] -ne 0x49 -or $bytes[13] -ne 0x48 -or $bytes[14] -ne 0x44 -or $bytes[15] -ne 0x52) {
        throw "PNG missing IHDR header: $path"
    }
    $w = ([int]$bytes[16] -shl 24) -bor ([int]$bytes[17] -shl 16) -bor ([int]$bytes[18] -shl 8) -bor [int]$bytes[19]
    $h = ([int]$bytes[20] -shl 24) -bor ([int]$bytes[21] -shl 16) -bor ([int]$bytes[22] -shl 8) -bor [int]$bytes[23]
    if ($w -le 0 -or $h -le 0) {
        throw "Invalid PNG dimensions ${w}x${h}: $path"
    }
    return @{ Width = $w; Height = $h }
}

function Stop-ProcessTreeCompat([Diagnostics.Process]$proc) {
    if ($null -eq $proc -or $proc.HasExited) { return }
    try {
        $killMethod = $proc.GetType().GetMethod('Kill', [type[]]@([bool]))
        if ($null -ne $killMethod) {
            $proc.Kill($true)
        }
        else {
            $proc.Kill()
        }
    }
    catch {
    }
}

function Get-HelperVersion([string]$exe, [int]$timeoutSec) {
    $psi = [Diagnostics.ProcessStartInfo]::new($exe)
    $psi.Arguments = '--version'
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $p = [Diagnostics.Process]::Start($psi)
    try {
        $stdout = $p.StandardOutput.ReadToEndAsync()
        $stderr = $p.StandardError.ReadToEndAsync()
        if (-not $p.WaitForExit($timeoutSec * 1000)) {
            Stop-ProcessTreeCompat $p
            throw 'portal-upscale.exe --version timed out.'
        }
        if ($p.ExitCode -ne 0) {
            throw "portal-upscale.exe --version failed (exit $($p.ExitCode)): $($stderr.Result)"
        }
        return $stdout.Result.Trim()
    }
    finally {
        $p.Dispose()
    }
}

# Validate parameters against Portal.AiHost.UpscaleHelper (DeviceChoice, Tiler, Upscaler) rules.
if ([string]::IsNullOrWhiteSpace($Device) -or $Device.Trim() -notmatch '^(?i)(cpu|dml(:\d+)?)$') {
    throw "Device must be cpu, dml, or dml:N (an adapter number). Got '$Device'."
}
$Device = $Device.Trim().ToLowerInvariant()
if ($Scale -notin @(0, 2, 4)) {
    throw "Scale must be 0 (model native), 2, or 4. Got $Scale."
}
if ($Tile -lt 32) { throw 'Tile must be at least 32.' }
if ($Overlap -lt 0 -or ($Overlap * 2) -ge $Tile) {
    throw 'Overlap must be >= 0 and under half the tile size (Overlap * 2 < Tile).'
}
if ($Threads -lt 0) { throw 'Threads must be >= 0.' }
if ($Runs -lt 1) { throw 'Runs must be at least 1.' }
if ($TimeoutSeconds -lt 1) { throw 'TimeoutSeconds must be at least 1.' }
if ($Width -lt 32 -or $Width -gt 4096) { throw 'Width must be 32..4096.' }
if ($Height -lt 32 -or $Height -gt 4096) { throw 'Height must be 32..4096.' }

if ($OutputJson) {
    $outJsonFull = [IO.Path]::GetFullPath($OutputJson)
    if ((Test-Path -LiteralPath $outJsonFull) -and -not $Force) {
        throw "OutputJson already exists (pass -Force to overwrite): $outJsonFull"
    }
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
    if (-not $HelperExe) {
        $HelperExe = $candidates[0]
    }
}

$helperPresent = Test-Path -LiteralPath $HelperExe -PathType Leaf
$helperVersion = $null
if ($helperPresent) {
    $HelperExe = Resolve-ExistingFile $HelperExe 'Upscale helper'
    $helperVersion = Get-HelperVersion $HelperExe ([Math]::Min($TimeoutSeconds, 15))
}
elseif (-not $DryRun) {
    throw 'No portal-upscale.exe found. Run scripts\build-upscale.ps1 or pass -HelperExe.'
}

if ($Model) {
    $Model = Resolve-ExistingFile $Model 'ONNX model'
}
elseif (-not $DryRun) {
    throw 'Pass -Model <path-to-model.onnx>, or pass -DryRun to validate without a model.'
}

# Fresh temp folder for outputs and results: existing files are never overwritten.
$outDir = Join-Path ([IO.Path]::GetTempPath()) ('portalaihost-measure-upscale-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 6))
New-Item -ItemType Directory -Path $outDir | Out-Null

$resolvedInputs = @()
$inputSource = 'user'
if ($InputPath -and $InputPath.Count -gt 0) {
    foreach ($item in $InputPath) {
        $resolvedInputs += Resolve-ExistingFile $item 'Input PNG'
    }
}
else {
    $inputSource = 'synthetic'
    $syntheticPng = Join-Path $outDir ("synthetic-${Width}x${Height}.png")
    New-SyntheticRgbPng -path $syntheticPng -w $Width -h $Height
    $resolvedInputs += $syntheticPng
}

$inputDims = @()
foreach ($inFile in $resolvedInputs) {
    $d = Read-PngDimensions $inFile
    $inputDims += [pscustomobject]@{ path = $inFile; leaf = (Split-Path -Leaf $inFile); width = $d.Width; height = $d.Height }
}

function Read-JsonLine([IO.StreamReader]$reader, [int]$timeoutSec, [string]$phase) {
    $task = $reader.ReadLineAsync()
    if (-not $task.Wait($timeoutSec * 1000)) {
        throw "Timed out waiting for portal-upscale.exe ($phase)."
    }
    $line = $task.Result
    if ($null -eq $line) {
        throw "portal-upscale.exe closed stdout unexpectedly ($phase)."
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

$results = @()
$loadSeconds = $null
$resolvedDevice = $Device
$fallbackReason = $null
$nativeScale = $Scale
$peakWorkingSet = 0L

if ($DryRun) {
    $sampleScale = if ($Scale -gt 0) { $Scale } else { 4 }
    $sampleLoad = @{ op = 'load'; id = 'load'; model = $(if ($Model) { $Model } else { 'model.onnx' }); device = $Device; tile = $Tile; overlap = $Overlap }
    if ($Threads -gt 0) { $sampleLoad['threads'] = $Threads }

    foreach ($entry in $inputDims) {
        $outW = $entry.width * $sampleScale
        $outH = $entry.height * $sampleScale
        $results += [pscustomobject]@{
            input = $entry.leaf
            run = 0
            scale = $sampleScale
            input_width = $entry.width
            input_height = $entry.height
            output_width = $outW
            output_height = $outH
            output_megapixels = [Math]::Round(($outW * $outH) / 1000000.0, 3)
            seconds = $null
            wall_seconds = $null
            ms_per_mp = $null
            mp_per_second = $null
            peak_working_set_bytes = $null
            output = $null
            status = 'dry_run'
        }
    }
}
else {
    $psi = [Diagnostics.ProcessStartInfo]::new($HelperExe)
    $psi.UseShellExecute = $false
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $psi.WorkingDirectory = Split-Path -Parent $HelperExe

    $proc = [Diagnostics.Process]::Start($psi)
    $stderrTask = $proc.StandardError.ReadToEndAsync()

    try {
        $utf8NoBom = New-Object Text.UTF8Encoding($false)
        $writer = New-Object IO.StreamWriter($proc.StandardInput.BaseStream, $utf8NoBom)
        $reader = New-Object IO.StreamReader($proc.StandardOutput.BaseStream, $utf8NoBom)

        $ready = Read-JsonLine $reader $TimeoutSeconds 'waiting for ready'
        if ($ready.event -ne 'ready') {
            throw "Expected 'ready' event from helper, got '$($ready.event)'."
        }

        Send-JsonLine $writer @{ op = 'ping' }
        $pong = Read-JsonLine $reader $TimeoutSeconds 'waiting for pong'
        if ($pong.event -ne 'pong') {
            throw "Expected 'pong' event from helper, got '$($pong.event)'."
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
        Send-JsonLine $writer $loadReq
        $loaded = Read-JsonLine $reader $TimeoutSeconds 'loading model'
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
        if ($effectiveScale -ne $nativeScale -and ($effectiveScale * 2) -ne $nativeScale) {
            throw "Model native scale is ${nativeScale}x; requested scale ${effectiveScale}x is not supported (only ${nativeScale}x or $($nativeScale / 2)x)."
        }

        if ($loaded.PSObject.Properties['peakWorkingSetBytes']) {
            $peakWorkingSet = [Math]::Max($peakWorkingSet, [long]$loaded.peakWorkingSetBytes)
        }

        Write-Host ("Loaded {0} on {1} (native x{2}, running x{3}) in {4}s" -f (Split-Path -Leaf $Model), $resolvedDevice, $nativeScale, $effectiveScale, $loadSeconds)
        if ($fallbackReason) {
            Write-Warning "Device fallback: $fallbackReason"
        }

        $caseIndex = 0
        foreach ($entry in $inputDims) {
            $caseIndex++
            $inputFile = $entry.path
            $inputLeaf = $entry.leaf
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
                Send-JsonLine $writer $req

                $done = $null
                while ($true) {
                    $msg = Read-JsonLine $reader $TimeoutSeconds "upscale $reqId"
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
                    input_width = $entry.width
                    input_height = $entry.height
                    output_width = $outW
                    output_height = $outH
                    output_megapixels = [Math]::Round($outMp, 3)
                    seconds = [Math]::Round($helperSec, 3)
                    wall_seconds = [Math]::Round($watch.Elapsed.TotalSeconds, 3)
                    ms_per_mp = [Math]::Round($msPerMp, 2)
                    mp_per_second = [Math]::Round($mpPerSec, 3)
                    peak_working_set_bytes = $runPeak
                    output = [string]$done.output
                    status = 'ok'
                }
            }
        }

        Send-JsonLine $writer @{ op = 'quit' }
        $null = $proc.WaitForExit(5000)
    }
    finally {
        Stop-ProcessTreeCompat $proc
        $stderrText = ''
        try { $stderrText = $stderrTask.GetAwaiter().GetResult() } catch { }
        if ($stderrText) {
            Set-Content -LiteralPath (Join-Path $outDir 'helper-stderr.log') -Value $stderrText
        }
        $proc.Dispose()
    }
}

$msValues = @($results | Where-Object { $null -ne $_.ms_per_mp } | ForEach-Object { [double]$_.ms_per_mp } | Sort-Object)
$medianMsPerMp = if ($msValues.Count -eq 0) { $null }
    elseif (($msValues.Count % 2) -eq 1) { $msValues[[int]($msValues.Count / 2)] }
    else { [Math]::Round(($msValues[$msValues.Count / 2 - 1] + $msValues[$msValues.Count / 2]) / 2.0, 2) }
$avgMsPerMp = if ($msValues.Count -gt 0) { [Math]::Round(($msValues | Measure-Object -Average).Average, 2) } else { $null }
$avgMpPerSec = if ($avgMsPerMp -and $avgMsPerMp -gt 0) { [Math]::Round(1000.0 / $avgMsPerMp, 3) } else { $null }

$cpuName = $null; $ramBytes = $null; $gpuNames = $null
try {
    $cpuName = (Get-CimInstance Win32_Processor | Select-Object -First 1).Name
    $ramBytes = (Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory
    $gpuNames = (Get-CimInstance Win32_VideoController | Select-Object -ExpandProperty Name) -join '; '
}
catch {
}

$report = [pscustomobject]@{
    schema_version = 1
    measured_at = (Get-Date).ToString('o')
    dry_run = [bool]$DryRun
    helper_exe = $HelperExe
    helper_present = $helperPresent
    helper_version = $helperVersion
    model = $(if ($Model) { $Model } else { $null })
    computer = @{
        cpu = $cpuName
        ram_bytes = $ramBytes
        gpu = $gpuNames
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
        input_source = $inputSource
        timeout_seconds = $TimeoutSeconds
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
$jsonContent = $report | ConvertTo-Json -Depth 6
Set-Content -LiteralPath $jsonPath -Value $jsonContent -Encoding UTF8

$finalJsonPath = $jsonPath
if ($OutputJson) {
    $outJsonFull = [IO.Path]::GetFullPath($OutputJson)
    $outParent = Split-Path -Parent $outJsonFull
    if ($outParent -and -not (Test-Path -LiteralPath $outParent)) {
        New-Item -ItemType Directory -Path $outParent -Force | Out-Null
    }
    Set-Content -LiteralPath $outJsonFull -Value $jsonContent -Encoding UTF8
    $finalJsonPath = $outJsonFull
}

$results | Format-Table input, run, scale, input_width, input_height, output_width, output_height, seconds, ms_per_mp, mp_per_second, peak_working_set_bytes, status -AutoSize |
    Out-String -Width 220 | Set-Content -LiteralPath $txtPath -Encoding UTF8
Get-Content -LiteralPath $txtPath
if ($DryRun) {
    Write-Host "Dry run OK ($($results.Count) case(s), input_source=$inputSource)."
}
else {
    Write-Host ("Summary: median {0} ms/MP, average {1} ms/MP ({2} MP/s), load {3}s" -f $medianMsPerMp, $avgMsPerMp, $avgMpPerSec, $loadSeconds)
}
Write-Host "Results: $finalJsonPath"
