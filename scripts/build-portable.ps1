<#
.SYNOPSIS
  Builds an unzip-and-run (unpackaged) x64 test build of Portal AI Host into builds\portable\<Name>\ and a .zip beside it.
.DESCRIPTION
  Same publish steps and engine layout as build-msix.ps1, but no package: the window (self-contained Windows App SDK)
  and the NativeAOT host sit side by side, with a portable.marker file that makes both keep their data under
  %LOCALAPPDATA%\PortalAIHost-portable. The engine folders (engine\vulkan, engine\cpu, optional ffmpeg, sdcpp, voice,
  upscale) are copied from -EngineRoot (default: this checkout's engine\ folder).
.PARAMETER Name
  Output name, for example PortalAIHost-1.0.6-beta1-portable-x64.
.PARAMETER EngineRoot
  Folder with the fetched engine folders (the gitignored engine\ of the main checkout).
.PARAMETER OutputDir
  Optional output folder (defaults to builds\portable).
.PARAMETER Tidy
  Produce a tidy zip: the root holds only PortalAIHost.exe (a small launcher), the notes and an app\ folder with everything else.
  Needs -TidyHelper (path to New-TidyPortableLayout.ps1) and -Version (for example 1.0.13).
.PARAMETER TidyHelper
  Path to New-TidyPortableLayout.ps1 (used with -Tidy).
.PARAMETER Version
  Numeric product version for the launcher (used with -Tidy).
.PARAMETER ReadmePath
  Optional README.txt for the tidy root.
.PARAMETER WhatToCheckPath
  Optional what-to-check note for the tidy root.
.PARAMETER PersonalBuild
  Build the personal flavour (cloud video backend, personal-only features) by setting PersonalBuild=true for the publishes.
.PARAMETER SkipVoiceModels
  Build the voice helper but do not fetch the speech models into engine\voice\models (the host then reads models from its own data folder).
.PARAMETER DryRun
  Validate build hardening, project paths, lock/catalogue JSON and engine root without publishing or creating builds\ files.
#>
[CmdletBinding()]
param(
    [string]$Name = '',
    [string]$EngineRoot,
    [string]$OutputDir,
    [switch]$DryRun,
    [switch]$PersonalBuild,
    [switch]$SkipVoiceModels,
    [switch]$Tidy,
    [string]$TidyHelper = '',
    [string]$Version = '',
    [string]$ReadmePath = '',
    [string]$WhatToCheckPath = ''
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if (-not $EngineRoot) { $EngineRoot = Join-Path $repo 'engine' }
$appDir = Join-Path $repo 'src\PortalAIHost.App'
$svcDir = Join-Path $repo 'src\PortalAIHost.Service'
$mcpDir = Join-Path $repo 'src\PortalAIHost.Mcp'
$vswhereDir = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if (Test-Path $vswhereDir) { $env:PATH = "$env:PATH;$vswhereDir" }

. (Join-Path $PSScriptRoot 'lib\Test-PackageCleanliness.ps1')
Assert-HardenedBuildConfiguration -Repo $repo
$jsonCount = Assert-LockAndCatalogueJson -Repo $repo
foreach ($d in $appDir, $svcDir, $mcpDir) {
    if (-not (Test-Path -LiteralPath $d)) { throw "Required project folder missing: $d" }
}

if ($PersonalBuild) {
    $env:PersonalBuild = 'true'
    # Shown in About and the tray tooltip so the build says what it is.
    $env:PersonalBuildCommit = (git -C $PSScriptRoot rev-parse --short HEAD 2>$null)
    $env:PersonalBuildDate = (Get-Date -Format 'yyyy-MM-dd')
}
if ($Tidy -and (-not $TidyHelper -or -not (Test-Path -LiteralPath $TidyHelper) -or -not $Version)) { throw '-Tidy needs -TidyHelper (existing script) and -Version.' }

if ($DryRun) {
    $presentEngines = @()
    foreach ($rel in @('vulkan', 'cpu', 'ffmpeg', 'voice', 'upscale', 'vision', 'vision-models', 'sdcpp\vulkan', 'sdcpp\cpu')) {
        if (Test-Path (Join-Path $EngineRoot $rel)) { $presentEngines += $rel }
        else { Write-Warning "engine\$rel not found: would be left out." }
    }
    Write-Host ("DryRun OK: Name={0} JsonFiles={1} PresentEngines=[{2}]" -f $(if ($Name) { $Name } else { '(default)' }), $jsonCount, ($presentEngines -join ','))
    return
}

if ([string]::IsNullOrWhiteSpace($Name)) { throw '-Name is required unless -DryRun is specified.' }
$work = Join-Path ([IO.Path]::GetTempPath()) ('portalaihost-portable-' + [guid]::NewGuid().ToString('N'))
$out = if ($OutputDir) { $OutputDir } else { Join-Path $repo 'builds\portable' }
$layout = Join-Path $out $Name
if (Test-Path $layout) { throw "$layout already exists; pick a new -Name." }

function Invoke-Publish([string]$project, [string[]]$extra) {
    $log = & dotnet publish $project -c Release @extra '-p:CrashEnvironment=dev' '-p:NoPdb=true' -m:1 -nr:false -nologo -v q 2>&1
    if ($LASTEXITCODE -ne 0) {
        $log | Select-String 'error' | Select-Object -First 5 | ForEach-Object { Write-Host $_.Line.Trim() }
        throw "dotnet publish failed: $project"
    }
}
function Copy-Engine([string]$rel, [string]$destRel) {
    $src = Join-Path $EngineRoot $rel
    if (-not (Test-Path $src)) { Write-Warning "engine\$rel not found: left out."; return $false }
    $dest = Join-Path $layout "engine\$destRel"
    New-Item -ItemType Directory -Force $dest | Out-Null
    Copy-Item (Join-Path $src '*') $dest -Recurse -Force
    Remove-Item (Join-Path $dest '.engine-fetch') -Force -ErrorAction SilentlyContinue
    return $true
}

try {
    New-Item -ItemType Directory -Force $work, $layout | Out-Null
    Invoke-Publish $svcDir @('-r', 'win-x64', '-o', (Join-Path $work 'svc'))
    Invoke-Publish $appDir @('-r', 'win-x64', '-p:Platform=x64', '-o', (Join-Path $work 'app'))
    Copy-Item (Join-Path $work 'app\*') $layout -Recurse -Force
    Copy-Item (Join-Path $work 'svc\PortalAIHost.Service.exe') $layout
    # MCP server for editors and chat apps (personal builds only; the Store package does not carry it).
    Invoke-Publish $mcpDir @('-r', 'win-x64', '-p:SelfContained=true', '-p:PublishSingleFile=true', '-o', (Join-Path $work 'mcp'))
    Copy-Item (Join-Path $work 'mcp\portal-ai-host-mcp.exe') $layout
    Get-ChildItem $layout -Recurse -Include *.pdb | Remove-Item -Force
    Get-ChildItem $layout -Filter 'aspnetcorev2_inprocess.dll' | Remove-Item -Force
    foreach ($exe in 'PortalAIHost.App.exe', 'PortalAIHost.Service.exe') {
        if (-not (Test-Path (Join-Path $layout $exe))) { throw "$exe missing from the publish." }
    }
    [IO.File]::WriteAllText((Join-Path $layout 'portable.marker'), "Portable mode: data lives in %LOCALAPPDATA%\PortalAIHost-portable. Delete this file to use the normal folders.`r`n")

    # Signed model lists (the host starts with downloads off without them).
    $catSrc = Join-Path $repo 'catalogue'
    $catDest = Join-Path $layout 'catalogue'
    New-Item -ItemType Directory -Force $catDest | Out-Null
    foreach ($f in 'catalogue.json', 'catalogue.json.sig', 'catalogue-gen.json', 'catalogue-gen.json.sig', 'catalogue-upscale.json', 'catalogue-upscale.json.sig') {
        if (Test-Path (Join-Path $catSrc $f)) { Copy-Item (Join-Path $catSrc $f) $catDest }
    }

    # Voice: compile the helper from source and fetch the pinned models into engine\voice (no download pin needed).
    if ($SkipVoiceModels) {
        if (-not (Test-Path (Join-Path $repo 'engine\voice\portal-voice-server.exe'))) { & (Join-Path $PSScriptRoot 'build-voice.ps1') }
    } else {
        & (Join-Path $PSScriptRoot 'prepare-voice.ps1')
    }

    $have = @()
    foreach ($e in @(@('vulkan', 'vulkan'), @('cpu', 'cpu'), @('ffmpeg', 'ffmpeg'), @('voice', 'voice'), @('upscale', 'upscale'),
                     # Face analysis: the helper and all pinned models (personal builds carry SFace; the Store gate does not apply here).
                     @('vision', 'vision'), @('vision-models', 'vision-models'),
                     @('sdcpp\vulkan', 'sdcpp\vulkan'), @('sdcpp\cpu', 'sdcpp\cpu'))) {
        if (Copy-Engine $e[0] $e[1]) { $have += $e[0] }
    }

    # engine\flavours.json: pins of the engine builds the host may download later (CUDA). Placeholder entries are listed
    # but the host refuses to install them.
    $list = @()
    foreach ($lf in Get-ChildItem (Join-Path $repo 'engine') -Filter '*.lock.json') {
        $l = Get-Content -Raw $lf.FullName | ConvertFrom-Json
        if (-not $l.PSObject.Properties['flavours']) { continue }
        foreach ($f in @($l.flavours)) {
            if ("$($f.arch)" -ne 'x64') { continue }
            $raw = ConvertTo-Json -InputObject $f -Depth 8 -Compress
            $ph = ($raw -match 'PLACEHOLDER') -or ("$($f.sha256)" -notmatch '^[0-9a-fA-F]{64}$') -or ([long]$f.size -le 0) -or (@($f.files).Count -eq 0)
            $f | Add-Member -NotePropertyName placeholder -NotePropertyValue ([bool]$ph) -Force
            $list += $f
        }
    }
    New-Item -ItemType Directory -Force (Join-Path $layout 'engine') | Out-Null
    [IO.File]::WriteAllText((Join-Path $layout 'engine\flavours.json'),
        (ConvertTo-Json -InputObject ([ordered]@{ schema = 1; flavours = @($list) }) -Depth 8), [Text.UTF8Encoding]::new($false))
    $real = @($list | Where-Object { -not $_.placeholder }).Count

    $scanned = Assert-PackageCleanliness -Layout $layout -Repo $repo

    $zip = Join-Path $out "$Name.zip"
    if (Test-Path $zip) { throw "$zip already exists." }
    if ($Tidy) {
        # The launcher keeps the name of the app it starts, so the window exe gets the product name inside app\.
        Rename-Item (Join-Path $layout 'PortalAIHost.App.exe') 'PortalAIHost.exe'
        $appPri = Join-Path $layout 'PortalAIHost.App.pri'
        if (Test-Path $appPri) { Rename-Item $appPri 'PortalAIHost.pri' }
        $tidyArgs = @{
            SourceDir = $layout; OutputDir = (Join-Path $out ($Name + '-tidy')); AppExeName = 'PortalAIHost.exe'
            IconPath = (Join-Path $appDir 'Assets\portalaihost.ico'); Version = $Version; ProductName = 'Portal AI Host'
            ZipPath = $zip
        }
        if ($ReadmePath) { $tidyArgs.ReadmePath = $ReadmePath }
        if ($WhatToCheckPath) { $tidyArgs.WhatToCheckPath = $WhatToCheckPath }
        & $TidyHelper @tidyArgs
    }
    else {
        Compress-Archive -Path (Join-Path $layout '*') -DestinationPath $zip -CompressionLevel Optimal
    }
    Write-Host ("Cleanliness: {0} files scanned, 0 PDBs, 0 leaks." -f $scanned)
    Write-Host ("Engines: {0}. CUDA entries: {1} listed, {2} real (not placeholder)." -f ($have -join ', '), @($list).Count, $real)
    Write-Host ("Zip: {0} ({1:N0} MB)" -f $zip, ((Get-Item $zip).Length / 1MB))
}
finally { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
