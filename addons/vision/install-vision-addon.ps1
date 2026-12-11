<#
Installs the personal-build vision add-on into a folder you choose (outside the Host's data folder).
Creates a Python venv, installs the packages from a hash-pinned lock file and copies the worker package.
Never downloads model weights and never touches the Host's data. Weights are copied in by hand (see README.txt).

  .\install-vision-addon.ps1 -Target D:\PortalPrivate\vision-addon -Lock .\requirements.lock.txt [-Device cuda|cpu]
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Target,
    [string]$Lock = (Join-Path $PSScriptRoot 'requirements.lock.txt'),
    [ValidateSet('cuda', 'cpu')][string]$Device = 'cuda',
    [switch]$AllowUnpinned,
    [switch]$UpdateWorker
)
$ErrorActionPreference = 'Stop'
$Target = [IO.Path]::GetFullPath($Target)
if (-not (Test-Path -LiteralPath $Lock) -and -not $AllowUnpinned) {
    throw "No lock file at $Lock. Generate one with pip-compile --generate-hashes (see requirements.in), or pass -AllowUnpinned."
}
New-Item -ItemType Directory -Force -Path $Target | Out-Null

$venv = Join-Path $Target 'venv'
if (-not (Test-Path -LiteralPath $venv)) {
    & py -3.12 -m venv $venv
    if ($LASTEXITCODE -ne 0) { throw 'Could not create the venv (Python 3.12 launcher "py -3.12" is needed).' }
}
$python = Join-Path $venv 'Scripts\python.exe'
if (Test-Path -LiteralPath $Lock) {
    & $python -m pip install --require-hashes -r $Lock
} else {
    & $python -m pip install -r (Join-Path $PSScriptRoot 'requirements.in')
}
if ($LASTEXITCODE -ne 0) { throw 'pip install failed.' }

$worker = Join-Path $Target 'worker'
$pkg = Join-Path $worker 'portal_vision'
if (Test-Path -LiteralPath $pkg) {
    if (-not $UpdateWorker) { throw "$pkg already exists. Pass -UpdateWorker to replace the worker package (only that folder is replaced)." }
    Remove-Item -LiteralPath $pkg -Recurse -Force   # the package folder this script created earlier
}
New-Item -ItemType Directory -Force -Path $worker | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'portal_vision') -Destination $pkg -Recurse
Get-ChildItem -LiteralPath $pkg -Recurse -Directory -Filter '__pycache__' | Remove-Item -Recurse -Force

New-Item -ItemType Directory -Force -Path (Join-Path $Target 'models') | Out-Null
$marker = Join-Path $Target 'install.json'
if (-not (Test-Path -LiteralPath $marker)) {
    @{ python = 'venv\Scripts\python.exe'; args = @('-m', 'portal_vision'); worker_dir = 'worker'; device = $Device } |
        ConvertTo-Json | Set-Content -LiteralPath $marker -Encoding UTF8
}
Write-Host "Installed to $Target"
Write-Host "Next: copy a model folder into $Targetmodels<id>, run  $python -m portal_vision describe <folder> <id> <caption|ocr> <transformers|rapidocr> non_commercial"
Write-Host "Then set PORTAL_VISION_ADDON=$Target for the portable Host and restart it."
