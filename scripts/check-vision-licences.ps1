<#
.SYNOPSIS
  Store gate for vision models: fails when a staged package layout holds a model the Store may not ship.
.DESCRIPTION
  Every .onnx file anywhere under <Layout> must be a model of the lock file (same file name and SHA-256)
  whose licence_class is commercial_ok and whose licence_review is absent or "cleared". Anything else - an unknown
  file, a non_commercial model, a pending review - throws, so the package is not built. build-msix.ps1 -Store calls it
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

if ($ListAllowed) {
    foreach ($m in $lock.models) { if (Test-Cleared $m) { $m.file } }
    return
}

if (-not $Layout) { throw '-Layout is required.' }
if (-not (Test-Path -LiteralPath $Layout)) { throw "Vision licence gate: the layout folder does not exist: $Layout" }

# The whole layout is scanned (not only engine\vision-models), so a model copied there by any other staging step counts too.
$bad = @()
$files = @(Get-ChildItem -LiteralPath $Layout -Recurse -File -Filter '*.onnx')
if ($files.Count -eq 0) { Write-Host 'Vision licence gate: no vision models staged.'; return }
foreach ($f in $files) {
    $m = $lock.models | Where-Object { $_.file -eq $f.Name } | Select-Object -First 1
    if (-not $m) { $bad += "$($f.Name): not in the lock file"; continue }
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $f.FullName).Hash.ToLowerInvariant()
    if ($hash -ne "$($m.sha256)".ToLowerInvariant()) { $bad += "$($f.Name): SHA-256 differs from the lock file"; continue }
    if (-not (Test-Cleared $m)) {
        $review = if ($m.PSObject.Properties['licence_review']) { $m.licence_review } else { 'none' }
        $bad += "$($f.Name): licence_class $($m.licence_class), licence_review $review"
    }
}
if ($bad.Count -gt 0) {
    throw ("Vision licence gate: the Store package may not ship these models:`n  " + ($bad -join "`n  "))
}
Write-Host 'Vision licence gate: passed.'
