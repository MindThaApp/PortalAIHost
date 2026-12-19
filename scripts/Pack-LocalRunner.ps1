<#
Packs Portal.LocalRunner into a local-folder NuGet feed.
The consuming apps (for example AI Portal) list this folder as the "portal-shared" source in their nuget.config
(a path relative to that nuget.config, pointing at PortalAIHost\builds\packages), so the default output below is that feed.
An existing .nupkg is never replaced: bump <Version> in the project file for a new package.
Usage: pwsh scripts\Pack-LocalRunner.ps1 [-SlotScript <build-slot script>] [-Out <folder>]
#>
param(
    [string]$SlotScript = '',
    [string]$Out = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Out) { $Out = Join-Path $root 'builds\packages' }

$csproj = Join-Path $root 'src\Portal.LocalRunner\Portal.LocalRunner.csproj'
if (-not (Test-Path -LiteralPath $csproj)) { throw "Missing project: $csproj" }

[xml]$xml = Get-Content -LiteralPath $csproj -Raw
$version = ($xml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
if (-not $version) { throw 'No <Version> in the project file.' }
$target = Join-Path $Out "Portal.LocalRunner.$version.nupkg"
if (Test-Path -LiteralPath $target) {
    throw "Package already exists: $target. Bump <Version> in Portal.LocalRunner.csproj; existing packages are never replaced."
}

New-Item -ItemType Directory -Force $Out | Out-Null

$tookSlot = $false
try {
    if ($SlotScript) {
        $slot = & $SlotScript -Take -Who "pack-localrunner"
        $tookSlot = $true
    }
    dotnet pack $csproj -c Release -nodeReuse:false -o $Out --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'dotnet pack failed.' }
}
finally {
    if ($tookSlot) { & $SlotScript -Release -Slot $slot }
}

if (-not (Test-Path -LiteralPath $target)) { throw "Pack finished but $target was not created." }
Write-Host $target
