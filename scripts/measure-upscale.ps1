<#
.SYNOPSIS
  Times one image upscale with the portal-upscale helper and writes a results file (skeleton).
.DESCRIPTION
  Starts the helper, loads a model, upscales one local image and records the load time, the upscale time and the
  output size. The result is written as results.json in a new run folder.

  Nothing this script does deletes or overwrites a file. The helper only reads the model and the input image and
  writes its new PNG into the run folder. The run folder is always a new, uniquely named folder, and the script
  stops if it already exists. Default location: %TEMP%. With -OutputFolder, the run folder is created inside it.

  Planned, not yet in this skeleton: several runs per device, peak memory, GPU counters, and the learned rates the
  host uses for its estimates. The owner runs this script on the target PC.
.PARAMETER Model
  The upscale model file (ONNX). Read only.
.PARAMETER Image
  The local test image. Read only.
.PARAMETER Helper
  The helper program. Default: engine\upscale\portal-upscale.exe in this repository (built by scripts\build-upscale.ps1).
.PARAMETER Device
  Device choice passed to the helper: auto, cpu or gpu (default auto).
.PARAMETER Threads
  Processor threads for the model (0 lets the runtime choose).
.PARAMETER OutputFolder
  Optional parent folder for the run folder. Default: %TEMP%.
.PARAMETER TimeoutSeconds
  How long to wait for each helper reply (default 600).
.EXAMPLE
  .\scripts\measure-upscale.ps1 -Model D:\models\realesrgan-x4.onnx -Image D:\test\sample-512.png -Device gpu
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$Model,
    [Parameter(Mandatory)] [string]$Image,
    [string]$Helper,
    [ValidateSet('auto', 'cpu', 'gpu')] [string]$Device = 'auto',
    [int]$Threads = 0,
    [string]$OutputFolder,
    [int]$TimeoutSeconds = 600
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if (-not $Helper) { $Helper = Join-Path $repo 'engine\upscale\portal-upscale.exe' }
foreach ($p in @($Model, $Image, $Helper)) {
    if (-not (Test-Path -LiteralPath $p -PathType Leaf)) { throw "Not found: $p" }
}

# A new run folder every time. New-Item fails if the name already exists, so nothing is overwritten.
$parent = if ($OutputFolder) { $OutputFolder } else { $env:TEMP }
$runDir = Join-Path $parent ('portal-upscale-measure-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $runDir -ErrorAction Stop | Out-Null

function Send-HelperRequest([System.Diagnostics.Process]$proc, [hashtable]$request) {
    $proc.StandardInput.WriteLine(($request | ConvertTo-Json -Compress))
    $proc.StandardInput.Flush()
}

function Receive-HelperEvent([System.Diagnostics.Process]$proc) {
    # One JSON line per reply; a reply that does not arrive in time ends the run.
    $task = $proc.StandardOutput.ReadLineAsync()
    if (-not $task.Wait([TimeSpan]::FromSeconds($TimeoutSeconds))) { throw "No reply from the helper within $TimeoutSeconds s." }
    if ($null -eq $task.Result) { throw 'The helper closed its output.' }
    return ($task.Result | ConvertFrom-Json)
}

$psi = [System.Diagnostics.ProcessStartInfo]::new($Helper)
$psi.UseShellExecute = $false
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.CreateNoWindow = $true
$proc = [System.Diagnostics.Process]::Start($psi)
try {
    $ready = Receive-HelperEvent $proc
    if ($ready.event -ne 'ready') { throw "Unexpected first reply: $($ready | ConvertTo-Json -Compress)" }

    # Load the model. The reply is 'loaded' (with the model's scale) or 'error'.
    $loadTimer = [System.Diagnostics.Stopwatch]::StartNew()
    Send-HelperRequest $proc @{ op = 'load'; id = 'load-1'; model = $Model; device = $Device; threads = $Threads }
    $reply = Receive-HelperEvent $proc
    $loadTimer.Stop()
    if ($reply.event -ne 'loaded') { throw "Load failed: $($reply.message)" }

    # Upscale one image into the run folder. The helper reports 'done' with the output path and its own timing.
    Send-HelperRequest $proc @{ op = 'upscale'; id = 'up-1'; input = $Image; outputDir = $runDir; name = 'measure' }
    do { $reply = Receive-HelperEvent $proc } while ($reply.event -eq 'progress')
    if ($reply.event -ne 'done') { throw "Upscale failed: $($reply.message)" }

    $result = [ordered]@{
        image          = (Split-Path -Leaf $Image)
        model          = (Split-Path -Leaf $Model)
        device         = $Device
        threads        = $Threads
        loadSeconds    = [math]::Round($loadTimer.Elapsed.TotalSeconds, 3)
        upscaleSeconds = [math]::Round([double]$reply.seconds, 3)
        outputWidth    = $reply.width
        outputHeight   = $reply.height
        output         = (Split-Path -Leaf $reply.output)
        measuredAt     = (Get-Date -Format 'o')
    }
    # TODO: repeat runs, peak memory, GPU counters, and the learned rates file the host reads.
    $resultPath = Join-Path $runDir 'results.json'
    $result | ConvertTo-Json | Set-Content -LiteralPath $resultPath -Encoding UTF8 -NoClobber
    Write-Output "Result written: $resultPath"
}
finally {
    # Ask the helper to quit; stop it only if it does not exit in time. This is the child process we started.
    try { Send-HelperRequest $proc @{ op = 'quit' } } catch { }
    if (-not $proc.WaitForExit(5000)) { $proc.Kill() }
    $proc.Dispose()
}
