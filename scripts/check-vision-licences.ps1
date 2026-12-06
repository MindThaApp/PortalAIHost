<#
.SYNOPSIS
  Store gate for vision models: fails when a staged package layout holds a model the Store may not ship.
.DESCRIPTION
  Every .onnx file under <Layout> must be a model of the vision lock file (same file name and SHA-256)
  whose licence_class is commercial_ok and whose licence_review is absent or "cleared". Anything else - an unknown
  file, a non_commercial model, a pending review, a stray model beside a helper or in the app root - throws, so the
  package is not built. The one exemption: a .onnx under engine\voice\models\<folder>, where <folder> is a model folder
  of engine\voice.lock.json with a permissive licence (the speech models, which that lock file licenses). build-msix.ps1 -Store calls it
  after staging. With -ListAllowed it only prints the file names the Store may ship (used to stage) and checks nothing.
.PARAMETER Layout
  The staged package folder.
.PARAMETER LockFile
  Default: engine\vision.lock.json of this checkout.
.PARAMETER VoiceLockFile
  Default: engine\voice.lock.json of this checkout. Names the licensed speech model folders under engine\voice\models.
#>
[CmdletBinding()]
param(
    [string]$Layout = '',
    [string]$LockFile = '',
    [string]$VoiceLockFile = '',
    [switch]$ListAllowed
)
$ErrorActionPreference = 'Stop'
if (-not $LockFile) { $LockFile = Join-Path (Split-Path -Parent $PSScriptRoot) 'engine\vision.lock.json' }
$lock = Get-Content -Raw -LiteralPath $LockFile | ConvertFrom-Json
if (-not $VoiceLockFile) { $VoiceLockFile = Join-Path (Split-Path -Parent $PSScriptRoot) 'engine\voice.lock.json' }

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

# Speech model folders (engine\voice\models\<folder>) whose licence the voice lock file records as permissive.
$permissive = @('Apache-2.0', 'MIT', 'BSD-2-Clause', 'BSD-3-Clause', 'CC-BY-4.0', 'CC0-1.0')
$voiceRoots = @()
if (Test-Path -LiteralPath $VoiceLockFile) {
    $voice = Get-Content -Raw -LiteralPath $VoiceLockFile | ConvertFrom-Json
    foreach ($vm in $voice.models) {
        if ($vm.folder -and ($permissive -contains "$($vm.license)") -and "$($vm.folder)" -notmatch '[\\/]|^\.') {
            $voiceRoots += ('engine/voice/models/' + $vm.folder + '/').ToLowerInvariant()
        }
    }
}
$layoutFull = (Resolve-Path -LiteralPath $Layout).Path.TrimEnd('\')

# The whole layout is scanned (not only engine\vision-models), so a model copied anywhere by any staging step counts too.
$bad = @()
$files = @(Get-ChildItem -LiteralPath $Layout -Recurse -File -Filter '*.onnx')
if ($files.Count -eq 0) { Write-Host 'Vision licence gate: no vision models staged.'; return }
foreach ($f in $files) {
    $rel = $f.FullName.Substring($layoutFull.Length).TrimStart('\').Replace('\', '/').ToLowerInvariant()
    if ($voiceRoots | Where-Object { $rel.StartsWith($_) }) { continue }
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
