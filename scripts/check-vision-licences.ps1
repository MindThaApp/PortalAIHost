<#
.SYNOPSIS
  Store gate for vision models: fails when a staged package layout holds a model the Store may not ship.
.DESCRIPTION
  Every .onnx and .json file under <Layout>\engine\vision-models must be a file of a model of the lock file (the model's
  main file or one of its parts: same file name and SHA-256) whose licence_class is commercial_ok and whose
  licence_review is absent or "cleared". Anything else - an unknown file, a non_commercial model, a pending review -
  throws, so the package is not built. build-msix.ps1 -Store calls it
  after staging. With -ListAllowed it only prints the file names the Store may ship (used to stage) and checks nothing.
.PARAMETER Layout
  The staged package folder.
.PARAMETER LockFile
  Default: engine\vision.lock.json of this checkout.
#>
[CmdletBinding()]
param(
    [string]$Layout = '',
    [string]$LockFile = '',
    [switch]$ListAllowed
)
$ErrorActionPreference = 'Stop'
if (-not $LockFile) { $LockFile = Join-Path (Split-Path -Parent $PSScriptRoot) 'engine\vision.lock.json' }
$lock = Get-Content -Raw -LiteralPath $LockFile | ConvertFrom-Json

function Test-Cleared($m) {
    $review = if ($m.PSObject.Properties['licence_review']) { "$($m.licence_review)" } else { '' }
    return ("$($m.licence_class)" -eq 'commercial_ok') -and ($review -eq '' -or $review -eq 'cleared')
}

# The files of a model: its main file and its parts (each with the model's licence).
function Get-ModelFiles($m) {
    [pscustomobject]@{ file = "$($m.file)"; sha256 = "$($m.sha256)"; model = $m }
    if ($m.PSObject.Properties['parts']) {
        foreach ($p in @($m.parts)) { [pscustomobject]@{ file = "$($p.file)"; sha256 = "$($p.sha256)"; model = $m } }
    }
}
$files = @($lock.models | ForEach-Object { Get-ModelFiles $_ })

if ($ListAllowed) {
    foreach ($f in $files) { if (Test-Cleared $f.model) { $f.file } }
    return
}

if (-not $Layout) { throw '-Layout is required.' }
$dir = Join-Path $Layout 'engine\vision-models'
if (-not (Test-Path -LiteralPath $dir)) { Write-Host 'Vision licence gate: no vision models staged.'; return }

$bad = @()
foreach ($f in Get-ChildItem -LiteralPath $dir -Recurse -File | Where-Object { $_.Extension -in '.onnx', '.json' }) {
    $entry = $files | Where-Object { $_.file -eq $f.Name } | Select-Object -First 1
    if (-not $entry) { $bad += "$($f.Name): not in the lock file"; continue }
    $m = $entry.model
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $f.FullName).Hash.ToLowerInvariant()
    if ($hash -ne $entry.sha256.ToLowerInvariant()) { $bad += "$($f.Name): SHA-256 differs from the lock file"; continue }
    if (-not (Test-Cleared $m)) {
        $review = if ($m.PSObject.Properties['licence_review']) { $m.licence_review } else { 'none' }
        $bad += "$($f.Name): licence_class $($m.licence_class), licence_review $review"
    }
}
if ($bad.Count -gt 0) {
    throw ("Vision licence gate: the Store package may not ship these models:`n  " + ($bad -join "`n  "))
}
Write-Host 'Vision licence gate: passed.'
