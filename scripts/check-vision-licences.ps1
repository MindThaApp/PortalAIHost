<#
.SYNOPSIS
  Store gate for models: fails when a staged package layout holds a model or runtime the Store may not ship.
.DESCRIPTION
  Weight files: every file under <Layout> with a weight extension (.onnx, .safetensors, .ckpt, .pt, .pth, .th, .bin,
  .gguf, .npz, .pkl, .h5, .pb, .ort, .tflite, .msgpack), and every .json file under <Layout>\engine\vision-models, must
  be a file of a model of the vision lock file or the music lock file (the model's main file or one of its parts: same
  file name and SHA-256) whose licence_class is commercial_ok and whose licence_review is absent or "cleared". Anything
  else - an unknown file, a non_commercial model, a pending review, a stray model beside a helper or in the app root -
  throws, so the package is not built. The one exemption: a file under engine\voice\models\<folder>, where <folder> is
  a model folder of engine\voice.lock.json with a permissive licence (the speech models, which that lock file licenses
  by the SHA-256 of their archive), and only for the weight types those models consist of (.onnx and .bin, or the
  entry's own "weight_extensions"). Any other weight type there needs its own lock entry like everywhere else.

  Music add-on guard (docs/design/music-stems.md section 4): the layout may hold no Python runtime, code or packages
  (python*.exe, pythonw.exe, python3*.dll, pythonXY.dll, python3*.zip, *._pth, libpython*, *.py, *.pyc, *.pyd, a
  site-packages or __pycache__ folder, an install.json add-on marker) and no file or folder whose name contains demucs,
  htdemucs or musdb. A .py file of a licensed speech model folder passes only when that voice lock entry lists it in
  "allowed_scripts" (path inside the folder).

  Archives (.zip, .7z, .rar, .tar, .tgz, .tbz, .tbz2, .txz, .tzst, .tar.gz/.bz2/.xz/.zst/.lz/.lz4/.lzma/.z) may hide any of the above, so each one must be on the
  "allowed_archives" list of the vision or music lock file ({ "path": "<path in the layout>", "sha256": "..." }) with the
  same SHA-256; anything else throws.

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
$weightExtensions = @('.onnx', '.safetensors', '.ckpt', '.pt', '.pth', '.th', '.bin', '.gguf', '.npz',
    '.pkl', '.h5', '.pb', '.ort', '.tflite', '.msgpack')
$voiceWeightExtensions = @('.onnx', '.bin')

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
# Get-Item, not Resolve-Path: it gives the long form of an 8.3 path (C:\Users\NAME~1\...), the same form Get-ChildItem
# gives the files, so relative paths come out right.
$layoutFull = (Get-Item -LiteralPath $Layout -Force).FullName.TrimEnd('\')
function Get-Relative($item) { $item.FullName.Substring($layoutFull.Length).TrimStart('\').Replace('\', '/') }

$all = @(Get-ChildItem -LiteralPath $Layout -Recurse -Force)
$weights = @($all | Where-Object { -not $_.PSIsContainer -and ($weightExtensions -contains $_.Extension.ToLowerInvariant()) })
if ($ListWeights) {
    foreach ($w in $weights) { '{0}  {1}' -f (Get-Relative $w), $w.Length }
    return
}

# Archives the lock files allow ({ path, sha256 }); every other archive in the layout fails.
function Get-AllowedArchives($lockObject) {
    if ($lockObject -and $lockObject.PSObject.Properties['allowed_archives']) {
        foreach ($a in @($lockObject.allowed_archives)) {
            if ("$($a.path)" -and "$($a.sha256)") {
                [pscustomobject]@{ path = "$($a.path)".Replace('\', '/').TrimStart('/').ToLowerInvariant(); sha256 = "$($a.sha256)".ToLowerInvariant() }
            }
        }
    }
}
$allowedArchives = @(Get-AllowedArchives $lock)

# Music models (the music lock file is optional: an older checkout has none).
if (Test-Path -LiteralPath $MusicLockFile) {
    $music = Get-Content -Raw -LiteralPath $MusicLockFile | ConvertFrom-Json
    $files += @($music.models | ForEach-Object { Get-ModelFiles $_ })
    $allowedArchives += @(Get-AllowedArchives $music)
}

# Speech model folders (engine\voice\models\<folder>) whose licence the voice lock file records as permissive, with the
# weight types they may hold and the scripts they may carry.
$permissive = @('Apache-2.0', 'MIT', 'BSD-2-Clause', 'BSD-3-Clause', 'CC-BY-4.0', 'CC0-1.0')
$voiceRoots = @()
if (Test-Path -LiteralPath $VoiceLockFile) {
    $voice = Get-Content -Raw -LiteralPath $VoiceLockFile | ConvertFrom-Json
    foreach ($vm in $voice.models) {
        if ($vm.folder -and ($permissive -contains "$($vm.license)") -and "$($vm.folder)" -notmatch '[\\/]|^\.') {
            $root = ('engine/voice/models/' + $vm.folder + '/').ToLowerInvariant()
            $exts = if ($vm.PSObject.Properties['weight_extensions']) { @($vm.weight_extensions | ForEach-Object { "$_".ToLowerInvariant() }) } else { $voiceWeightExtensions }
            $scripts = if ($vm.PSObject.Properties['allowed_scripts']) {
                @($vm.allowed_scripts | ForEach-Object { $root + "$_".Replace('\', '/').TrimStart('/').ToLowerInvariant() })
            } else { @() }
            $voiceRoots += [pscustomobject]@{ root = $root; extensions = $exts; scripts = $scripts }
        }
    }
}
function Get-VoiceRoot([string]$rel) { $voiceRoots | Where-Object { $rel.StartsWith($_.root) } | Select-Object -First 1 }

$bad = @()

# No Python runtime, code, packages or add-on marker, nothing named like Demucs or MUSDB, and no archive the lock files do
# not allow, anywhere in the layout.
foreach ($item in $all) {
    $name = $item.Name.ToLowerInvariant()
    $rel = Get-Relative $item
    if ($name -match 'demucs|musdb') { $bad += "${rel}: Demucs and MUSDB18 files may not ship (non-commercial training data)"; continue }
    if ($item.PSIsContainer) {
        if ($name -eq 'site-packages' -or $name -eq '__pycache__') { $bad += "${rel}: a Python package folder may not ship" }
        continue
    }
    $ext = $item.Extension.ToLowerInvariant()
    $python = $name -like 'python*.exe' -or $name -eq 'pythonw.exe' -or $name -like 'python3*.dll' -or $name -match '^python\d+\.dll$' -or
        $name -like 'python3*.zip' -or $name -like 'libpython*' -or $ext -eq '._pth' -or $ext -eq '.pyd' -or $ext -eq '.pyc' -or
        $name -eq 'install.json'
    if (-not $python -and $ext -eq '.py') {
        $voiceRoot = Get-VoiceRoot $rel.ToLowerInvariant()
        $python = -not ($voiceRoot -and ($voiceRoot.scripts -contains $rel.ToLowerInvariant()))
    }
    if ($python) { $bad += "${rel}: a Python runtime, code or add-on file may not ship"; continue }
    # .tar.<compression> only: .NET ships System.Formats.Tar.dll, which is not an archive.
    if ($name -match '\.(zip|7z|rar|tar|tgz|tbz|tbz2|txz|tzst)$' -or $name -match '\.tar\.(gz|bz2|xz|zst|lz|lz4|lzma|z)$') {
        $relLower = $rel.ToLowerInvariant()
        $allowed = @($allowedArchives | Where-Object { $_.path -eq $relLower })
        if ($allowed.Count -eq 0) { $bad += "${rel}: an archive not on a lock file's allowed_archives list"; continue }
        $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $item.FullName).Hash.ToLowerInvariant()
        if (-not ($allowed | Where-Object { $_.sha256 -eq $hash })) { $bad += "${rel}: archive SHA-256 differs from the lock file" }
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
    $voiceRoot = Get-VoiceRoot $rel
    if ($voiceRoot -and ($voiceRoot.extensions -contains $f.Extension.ToLowerInvariant())) { continue }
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
