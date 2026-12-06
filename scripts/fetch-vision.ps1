<#
.SYNOPSIS
  Downloads the pinned vision models of engine/vision.lock.json into engine/vision-models and verifies size and SHA-256.
.DESCRIPTION
  Each model file is downloaded to a temp folder, checked, and only then moved in under its pinned name. A model may be
  several files (the main file plus its parts: the picture-and-text embedding model has a text tower and a tokenizer).
  A file that is already there with the pinned SHA-256 is kept; a file with the pinned name but other content is left
  alone and reported (nothing is overwritten). Nothing else in the folder is touched. Downloads come from the opencv_zoo
  URL of the lock file or from the pinned Hugging Face commit of the embedding model, nowhere else.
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
$hfPrefix = 'https://huggingface.co/onnx-community/siglip2-base-patch16-224-ONNX/resolve/ba1f3b0843f24bc5417d38e19c37b287d719b2f4/'

# Every file to fetch: a model's main file and its parts, each with its download URL.
function Get-ModelFiles($m) {
    $main = [pscustomobject]@{ id = $m.id; file = $m.file; sha256 = $m.sha256; size = $m.size; url = $(if ($m.PSObject.Properties['url']) { $m.url } else { "$($lock.source)/$($m.dir)/$($m.file)" }); licence = $m.licence_class; review = $(if ($m.PSObject.Properties['licence_review']) { $m.licence_review } else { '' }) }
    $main
    if ($m.PSObject.Properties['parts']) {
        foreach ($p in @($m.parts)) {
            [pscustomobject]@{ id = "$($m.id)/$($p.role)"; file = $p.file; sha256 = $p.sha256; size = $p.size; url = $p.url; licence = $m.licence_class; review = $main.review }
        }
    }
}

$files = @($lock.models | ForEach-Object { Get-ModelFiles $_ })
foreach ($f in $files) {
    if ("$($f.sha256)" -notmatch '^[0-9a-fA-F]{64}$' -or [long]$f.size -le 0 -or "$($f.file)" -notmatch '^[A-Za-z0-9_.-]+\.(onnx|json)$') {
        throw "$($f.id): engine/vision.lock.json holds a placeholder or bad pin. Nothing was downloaded."
    }
    if (-not ($f.url.StartsWith("$($lock.source)/") -or $f.url.StartsWith($hfPrefix))) {
        throw "$($f.id): the download URL is not one of the pinned sources. Nothing was downloaded."
    }
}

New-Item -ItemType Directory -Force -Path $ModelRoot | Out-Null
$work = Join-Path ([IO.Path]::GetTempPath()) ("portalaihost-vision-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    foreach ($m in $files) {
        $dest = Join-Path $ModelRoot $m.file
        if (Test-Path -LiteralPath $dest) {
            $have = (Get-FileHash -Algorithm SHA256 -LiteralPath $dest).Hash.ToLowerInvariant()
            if ($have -eq $m.sha256.ToLowerInvariant()) { Write-Host "$($m.id): up to date"; continue }
            Write-Warning "$($m.id): $dest exists with other content; left alone. Move it away by hand to fetch the pinned file."
            continue
        }
        $tmp = Join-Path $work $m.file
        Write-Host "$($m.id): downloading $($m.file)"
        Invoke-WebRequest -Uri $m.url -OutFile $tmp -UseBasicParsing
        if ((Get-Item $tmp).Length -ne [long]$m.size) { throw "$($m.file): size mismatch. Nothing was installed." }
        $hash = (Get-FileHash -Algorithm SHA256 $tmp).Hash.ToLowerInvariant()
        if ($hash -ne $m.sha256.ToLowerInvariant()) { throw "$($m.file): SHA-256 mismatch (got $hash). Nothing was installed." }
        Move-Item -LiteralPath $tmp -Destination $dest
        Write-Host "$($m.id): installed ($($m.licence)$(if ($m.review) { ', licence review ' + $m.review }))"
    }
}
finally {
    if ((Test-Path $work) -and $work.Contains('portalaihost-vision-')) { Remove-Item -Recurse -Force -LiteralPath $work }
}
