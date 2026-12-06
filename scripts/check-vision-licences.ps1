<#
.SYNOPSIS
  Store gate for models: fails when a staged package layout holds a model or runtime the Store may not ship.
.DESCRIPTION
  Weight files: every file under <Layout> with a weight extension (.onnx, .safetensors, .ckpt, .pt, .pth, .th, .bin,
  .gguf, .npz), and every .json file under <Layout>\engine\vision-models, must be a file of a model of the vision lock
  file or the music lock file (the model's main file or one of its parts: same file name and SHA-256) whose
  licence_class is commercial_ok and whose licence_review is absent or "cleared". Anything else - an unknown file, a
  non_commercial model, a pending review, a stray model beside a helper or in the app root - throws, so the package is
  not built. The one exemption: a weight file under engine\voice\models\<folder>, where <folder> is a model folder of
  engine\voice.lock.json with a permissive licence (the speech models, which that lock file licenses).

  Music add-on guard (docs/design/music-stems.md section 4): the layout may hold no Python runtime or packages
  (python*.exe, pythonw.exe, python3*.dll, *.pyd, a site-packages folder, an install.json add-on marker) and no file or
  folder whose name contains demucs, htdemucs or musdb.

  build-msix.ps1 -Store calls it after staging. With -ListAllowed it only prints the vision file names the Store may ship
  (used to stage) and checks nothing. With -ListWeights it only prints every weight-like file of the layout (a dry run
  before the rule changes) and checks nothing.
.PARAMETER Layout
  The staged package folder.
.PARAMETER LockFile
  Default: engine\vision.lock.json of this checkout.
.PARAMETER VoiceLockFile
  Default: engine\voice.lock.json of this checkout. Names the licensed speech model folders under engine\voice\models.
.PARAMETER MusicLockFile
  Default: engine\music.lock.json of this checkout. Its cleared models join the allowed list.
#>
[CmdletBinding()]
param(
    [string]$Layout = '',
    [string]$LockFile = '',
    [string]$VoiceLockFile = '',
    [string]$MusicLockFile = '',
    [switch]$ListAllowed,
    [switch]$ListWeights
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if (-not $LockFile) { $LockFile = Join-Path $repo 'engine\vision.lock.json' }
$lock = Get-Content -Raw -LiteralPath $LockFile | ConvertFrom-Json
if (-not $VoiceLockFile) { $VoiceLockFile = Join-Path $repo 'engine\voice.lock.json' }
if (-not $MusicLockFile) { $MusicLockFile = Join-Path $repo 'engine\music.lock.json' }
$weightExtensions = @('.onnx', '.safetensors', '.ckpt', '.pt', '.pth', '.th', '.bin', '.gguf', '.npz')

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
if (-not (Test-Path -LiteralPath $Layout)) { throw "Model licence gate: the layout folder does not exist: $Layout" }
$layoutFull = (Resolve-Path -LiteralPath $Layout).Path.TrimEnd('\')
function Get-Relative($item) { $item.FullName.Substring($layoutFull.Length).TrimStart('\').Replace('\', '/') }

$all = @(Get-ChildItem -LiteralPath $Layout -Recurse -Force)
$weights = @($all | Where-Object { -not $_.PSIsContainer -and ($weightExtensions -contains $_.Extension.ToLowerInvariant()) })
if ($ListWeights) {
    foreach ($w in $weights) { '{0}  {1}' -f (Get-Relative $w), $w.Length }
    return
}

# Music models (the music lock file is optional: an older checkout has none).
if (Test-Path -LiteralPath $MusicLockFile) {
    $music = Get-Content -Raw -LiteralPath $MusicLockFile | ConvertFrom-Json
    $files += @($music.models | ForEach-Object { Get-ModelFiles $_ })
}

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

$bad = @()

# No Python runtime, packages or add-on marker, and nothing named like Demucs or MUSDB, anywhere in the layout.
foreach ($item in $all) {
    $name = $item.Name.ToLowerInvariant()
    $rel = Get-Relative $item
    if ($name -match 'demucs|musdb') { $bad += "${rel}: Demucs and MUSDB18 files may not ship (non-commercial training data)"; continue }
    if ($item.PSIsContainer) {
        if ($name -eq 'site-packages') { $bad += "${rel}: a Python package folder may not ship" }
        continue
    }
    if ($name -like 'python*.exe' -or $name -eq 'pythonw.exe' -or $name -like 'python3*.dll' -or $item.Extension -eq '.pyd' -or $name -eq 'install.json') {
        $bad += "${rel}: a Python runtime or add-on file may not ship"
    }
}

# The whole layout is scanned (not only engine\vision-models), so a model copied anywhere by any staging step counts too.
$staged = @($weights)
$visionDir = Join-Path $Layout 'engine\vision-models'
if (Test-Path -LiteralPath $visionDir) {
    $staged += @(Get-ChildItem -LiteralPath $visionDir -Recurse -File -Filter '*.json')
}
foreach ($f in $staged) {
    $rel = (Get-Relative $f).ToLowerInvariant()
    if ($voiceRoots | Where-Object { $rel.StartsWith($_) }) { continue }
    $named = @($files | Where-Object { $_.file -eq $f.Name })
    if ($named.Count -eq 0) { $bad += "$($f.Name): not in a lock file"; continue }
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $f.FullName).Hash.ToLowerInvariant()
    $entry = $named | Where-Object { $_.sha256.ToLowerInvariant() -eq $hash } | Select-Object -First 1
    if (-not $entry) { $bad += "$($f.Name): SHA-256 differs from the lock file"; continue }
    $m = $entry.model
    if (-not (Test-Cleared $m)) {
        $review = if ($m.PSObject.Properties['licence_review']) { $m.licence_review } else { 'none' }
        $bad += "$($f.Name): licence_class $($m.licence_class), licence_review $review"
    }
}
if ($bad.Count -gt 0) {
    throw ("Model licence gate: the Store package may not ship these files:`n  " + ($bad -join "`n  "))
}
if ($staged.Count -eq 0) { Write-Host 'Model licence gate: passed (no models staged).'; return }
Write-Host 'Model licence gate: passed.'
