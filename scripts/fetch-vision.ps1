<#
.SYNOPSIS
  Downloads the pinned vision models of engine/vision.lock.json into engine/vision-models and verifies size and SHA-256.
.DESCRIPTION
  Each model is downloaded to a temp folder, checked, and only then moved in under its pinned name. A file that is
  already there with the pinned SHA-256 is kept; a file with the pinned name but other content is left alone and
  reported (nothing is overwritten). Nothing else in the folder is touched.
.PARAMETER ModelRoot
  Target folder (default: engine\vision-models of this checkout).
#>
[CmdletBinding()]
param([string]$ModelRoot = '')
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$lock = Get-Content -Raw (Join-Path $repoRoot 'engine\vision.lock.json') | ConvertFrom-Json
if (-not $ModelRoot) { $ModelRoot = Join-Path $repoRoot 'engine\vision-models' }
if ($lock.source -ne 'https://media.githubusercontent.com/media/opencv/opencv_zoo/main/models') {
    throw 'engine/vision.lock.json source is not the opencv_zoo URL.'
}
foreach ($m in $lock.models) {
    if ("$($m.sha256)" -notmatch '^[0-9a-fA-F]{64}$' -or [long]$m.size -le 0 -or "$($m.file)" -notmatch '^[A-Za-z0-9_.-]+\.onnx$') {
        throw "$($m.id): engine/vision.lock.json holds a placeholder or bad pin. Nothing was downloaded."
    }
}

New-Item -ItemType Directory -Force -Path $ModelRoot | Out-Null
$work = Join-Path ([IO.Path]::GetTempPath()) ("portalaihost-vision-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    foreach ($m in $lock.models) {
        $dest = Join-Path $ModelRoot $m.file
        if (Test-Path -LiteralPath $dest) {
            $have = (Get-FileHash -Algorithm SHA256 -LiteralPath $dest).Hash.ToLowerInvariant()
            if ($have -eq $m.sha256.ToLowerInvariant()) { Write-Host "$($m.id): up to date"; continue }
            Write-Warning "$($m.id): $dest exists with other content; left alone. Move it away by hand to fetch the pinned file."
            continue
        }
        $tmp = Join-Path $work $m.file
        Write-Host "$($m.id): downloading $($m.file)"
        Invoke-WebRequest -Uri "$($lock.source)/$($m.dir)/$($m.file)" -OutFile $tmp -UseBasicParsing
        if ((Get-Item $tmp).Length -ne [long]$m.size) { throw "$($m.file): size mismatch. Nothing was installed." }
        $hash = (Get-FileHash -Algorithm SHA256 $tmp).Hash.ToLowerInvariant()
        if ($hash -ne $m.sha256.ToLowerInvariant()) { throw "$($m.file): SHA-256 mismatch (got $hash). Nothing was installed." }
        Move-Item -LiteralPath $tmp -Destination $dest
        Write-Host "$($m.id): installed ($($m.licence_class)$(if ($m.licence_review) { ', licence review ' + $m.licence_review }))"
    }
}
finally {
    if ((Test-Path $work) -and $work.Contains('portalaihost-vision-')) { Remove-Item -Recurse -Force -LiteralPath $work }
}
