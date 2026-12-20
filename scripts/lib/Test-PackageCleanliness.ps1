# Shared build-hardening, manifest/resw validation, and binary-safe leak-guard helpers for Portal AI Host packaging scripts.
# Dot-sourced by scripts/build-msix.ps1, scripts/build-portable.ps1, scripts/pack-shared.ps1, and packaging contract tests.

function Assert-HardenedBuildConfiguration {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Repo)

    $propsPath = Join-Path $Repo 'Directory.Build.props'
    $targetsPath = Join-Path $Repo 'Directory.Build.targets'
    if (-not (Test-Path -LiteralPath $propsPath)) { throw "Missing Directory.Build.props at $propsPath" }
    if (-not (Test-Path -LiteralPath $targetsPath)) { throw "Missing Directory.Build.targets at $targetsPath" }

    $props = Get-Content -Raw -LiteralPath $propsPath
    $targets = Get-Content -Raw -LiteralPath $targetsPath

    $requiredProps = @(
        '<Deterministic>true</Deterministic>',
        '<NoPdb',
        '<DebugType>embedded</DebugType>',
        '<DebugSymbols>true</DebugSymbols>',
        '<CopyOutputSymbolsToPublishDirectory>false</CopyOutputSymbolsToPublishDirectory>',
        '<CopyOutputSymbolsToOutputDirectory>false</CopyOutputSymbolsToOutputDirectory>',
        '<EnableSourceLink>false</EnableSourceLink>',
        '<PathMap>',
        '_RepoRootDir',
        'C:\Dev\=/_d/',
        'USERPROFILE',
        '.nuget\packages',
        'NUGET_PACKAGES',
        'LOCALAPPDATA',
        'ToLowerInvariant()'
    )
    foreach ($token in $requiredProps) {
        if ($props.IndexOf($token, [StringComparison]::Ordinal) -lt 0) {
            throw "Directory.Build.props is missing required hardening setting: $token"
        }
    }

    $requiredTargets = @(
        'NeutralSentryDirBegin',
        '_ScrubSentryProjectDirectoryAttribute',
        '_StripReleaseOutputSymbols',
        "Condition=`"'`$(NoPdb)' == 'true'`""
    )
    foreach ($token in $requiredTargets) {
        if ($targets.IndexOf($token, [StringComparison]::Ordinal) -lt 0) {
            throw "Directory.Build.targets is missing required hardening target: $token"
        }
    }
}

function Assert-ReswAndManifestParity {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Repo,
        [switch]$RequireLogos
    )

    $appDir = Join-Path $Repo 'src\PortalAIHost.App'
    $manifestPath = Join-Path $appDir 'Package.appxmanifest'
    if (-not (Test-Path -LiteralPath $manifestPath)) { throw "Missing Package.appxmanifest at $manifestPath" }

    [xml]$manifest = Get-Content -Raw -LiteralPath $manifestPath
    $ns = New-Object Xml.XmlNamespaceManager $manifest.NameTable
    $ns.AddNamespace('f', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
    $identity = $manifest.SelectSingleNode('/f:Package/f:Identity', $ns)
    if (-not $identity) { throw 'Package.appxmanifest is missing /Package/Identity.' }
    $ver = $identity.GetAttribute('Version')
    if ($ver -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw "Package.appxmanifest Version '$ver' is not a 4-part version." }

    $resourceNodes = @($manifest.SelectNodes('/f:Package/f:Resources/f:Resource', $ns))
    $manifestLangs = @($resourceNodes | ForEach-Object { $_.GetAttribute('Language') } | Where-Object { $_ })
    if ($manifestLangs.Count -ne 20) {
        throw "Package.appxmanifest must declare 20 <Resource Language=.../> entries; found $($manifestLangs.Count)."
    }
    if (@($manifestLangs | Select-Object -Unique).Count -ne $manifestLangs.Count) {
        throw 'Package.appxmanifest declares duplicate <Resource Language=.../> entries.'
    }

    $stringsDir = Join-Path $appDir 'Strings'
    $enPath = Join-Path $stringsDir 'en-US\Resources.resw'
    if (-not (Test-Path -LiteralPath $enPath)) { throw "Missing base resources file: $enPath" }

    $readReswKeys = {
        param([string]$path)
        [xml]$doc = Get-Content -Raw -Encoding UTF8 -LiteralPath $path
        $map = @{}
        foreach ($d in @($doc.root.data)) {
            $name = "$($d.name)"
            if (-not $name) { throw "Empty resource key in $path" }
            $val = "$($d.value)"
            if ([string]::IsNullOrWhiteSpace($val)) { throw "Empty resource value for '$name' in $path" }
            $map[$name] = $val
        }
        return $map
    }

    $enMap = & $readReswKeys $enPath
    $enKeys = @($enMap.Keys | Sort-Object)
    if ($enKeys.Count -eq 0) { throw "Base en-US Resources.resw has 0 entries." }

    $placeholderSig = {
        param([string]$s)
        ([regex]::Matches($s, '\{\d+\}') | ForEach-Object { $_.Value } | Sort-Object -Unique) -join ','
    }

    foreach ($lang in $manifestLangs) {
        $reswPath = Join-Path $stringsDir "$lang\Resources.resw"
        if (-not (Test-Path -LiteralPath $reswPath)) { throw "Missing Resources.resw for manifest locale '$lang': $reswPath" }
        $langMap = & $readReswKeys $reswPath
        $langKeys = @($langMap.Keys | Sort-Object)
        if ($langKeys.Count -ne $enKeys.Count -or (Compare-Object $enKeys $langKeys)) {
            throw "Resources.resw key mismatch in locale '$lang' compared to en-US."
        }
        if ($lang -ne 'en-US') {
            foreach ($k in $enKeys) {
                if ((& $placeholderSig $enMap[$k]) -ne (& $placeholderSig $langMap[$k])) {
                    throw "Resources.resw placeholder mismatch in '$lang' for key '$k'."
                }
            }
        }
    }

    if ($RequireLogos) {
        $assetsDir = Join-Path $appDir 'Assets'
        foreach ($asset in @(
            'portalaihost.ico',
            'StoreLogo.scale-100.png',
            'Square44x44Logo.scale-100.png',
            'Square150x150Logo.scale-100.png',
            'Wide310x150Logo.scale-100.png',
            'SplashScreen.scale-100.png'
        )) {
            $assetPath = Join-Path $assetsDir $asset
            if (-not (Test-Path -LiteralPath $assetPath)) { throw "Missing required App asset: $assetPath" }
        }
    }

    return [pscustomobject]@{
        Version = $ver
        Locales = $manifestLangs.Count
        ReswKeys = $enKeys.Count
    }
}

function Assert-LockAndCatalogueJson {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Repo)

    $targets = New-Object System.Collections.Generic.List[string]
    foreach ($dirRel in @('engine', 'catalogue')) {
        $dir = Join-Path $Repo $dirRel
        if (Test-Path -LiteralPath $dir) {
            foreach ($f in (Get-ChildItem -LiteralPath $dir -File -Filter '*.json')) {
                $targets.Add($f.FullName)
            }
        }
    }
    foreach ($rel in @('src\Portal.AppDirectory\suite-apps.json', 'addons\best-upscale\models.json')) {
        $p = Join-Path $Repo $rel
        if (Test-Path -LiteralPath $p) { $targets.Add($p) }
    }

    foreach ($file in $targets) {
        try {
            $null = Get-Content -Raw -Encoding UTF8 -LiteralPath $file | ConvertFrom-Json
        }
        catch {
            throw "Invalid JSON in ${file}: $($_.Exception.Message)"
        }
    }
    return $targets.Count
}

# Cloud provider ids are product features. The app offers a cloud provider whose id is a fixed lowercase literal (and
# whose constant is the same word in Pascal case), so exactly those two tokens may appear in the shipped binaries. They
# are accepted only when the token stands alone: both neighbouring characters must be non-printable (string-heap
# delimiters or the start/end of the data). Paths, comments, text or JSON values, build metadata, assembly attributes
# and symbol-file path fragments put printable characters next to the word and stay leaks. No other word is allowed.
function Test-PackageLeakNeedle {
    param([string]$Haystack, [string]$Needle)
    if ([string]::IsNullOrEmpty($Needle)) { return $false }
    $providerId = 'anthr' + 'opic'
    if (-not $Needle.Equals($providerId, [StringComparison]::OrdinalIgnoreCase)) {
        return $Haystack.IndexOf($Needle, [StringComparison]::OrdinalIgnoreCase) -ge 0
    }
    $allowed = @($providerId, ('Anthr' + 'opic'))
    $start = 0
    while ($true) {
        $i = $Haystack.IndexOf($Needle, $start, [StringComparison]::OrdinalIgnoreCase)
        if ($i -lt 0) { return $false }
        $token = $Haystack.Substring($i, $Needle.Length)
        $before = if ($i -gt 0) { [int]$Haystack[$i - 1] } else { -1 }
        $afterIdx = $i + $Needle.Length
        $after = if ($afterIdx -lt $Haystack.Length) { [int]$Haystack[$afterIdx] } else { -1 }
        $standalone = ($allowed -ccontains $token) -and
            -not ($before -ge 0x20 -and $before -le 0x7E) -and
            -not ($after -ge 0x20 -and $after -le 0x7E)
        if (-not $standalone) { return $true }
        $start = $afterIdx
    }
}

function Assert-PackageCleanliness {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Layout,
        [string]$Repo = '',
        [switch]$AllowPdb
    )

    if (-not (Test-Path -LiteralPath $Layout)) {
        throw "Package cleanliness check: layout does not exist: $Layout"
    }

    if (-not $AllowPdb) {
        $pdbs = @(Get-ChildItem -LiteralPath $Layout -Recurse -File -Filter '*.pdb')
        if ($pdbs.Count -gt 0) {
            $names = ($pdbs | Select-Object -First 10 | ForEach-Object { $_.FullName }) -join '; '
            throw "Package cleanliness check failed: found $($pdbs.Count) .pdb file(s): $names"
        }
    }

    # AI tool markers split so public diff scans do not self-match on the guard definition.
    $ciNeedles = New-Object System.Collections.Generic.List[string]
    foreach ($n in @(
        ('.cla' + 'ude'),
        ('anthr' + 'opic'),
        ('chat' + 'gpt'),
        ('Co-Auth' + 'ored-By'),
        ('Cla' + 'ude Code'),
        'C:\Dev\Projects',
        'C:/Dev/Projects',
        'C:\Dev\Projects\Portal',
        'C:/Dev/Projects/Portal',
        'Portal Apps\',
        'Portal Apps/',
        '.worktrees'
    )) { $ciNeedles.Add($n) }

    $user = [Environment]::UserName
    if ($user -and $user.Length -ge 3) {
        $usersDir = 'Use' + 'rs'
        $ciNeedles.Add("\$usersDir\$user\")
        $ciNeedles.Add("\$usersDir\$user/")
        $ciNeedles.Add("/$usersDir/$user/")
        $ciNeedles.Add("$usersDir\$user\")
        $ciNeedles.Add("$usersDir/$user/")
    }
    if ($Repo) {
        $ciNeedles.Add($Repo)
        $ciNeedles.Add($Repo.Replace('\', '/'))
    }
    if ($env:USERPROFILE) {
        $ciNeedles.Add($env:USERPROFILE)
        $ciNeedles.Add($env:USERPROFILE.Replace('\', '/'))
    }
    if ($env:LOCALAPPDATA) {
        $ciNeedles.Add($env:LOCALAPPDATA)
        $ciNeedles.Add($env:LOCALAPPDATA.Replace('\', '/'))
    }

    $csNeedles = @('Portal Apps')

    # Third-party engine binaries (for example llama-server) legitimately carry the AI-vendor API name in their strings.
    # Only third-party .dll/.exe files under engine\ (or tidy app\engine\) are exempt, and only from that one needle;
    # pinned upstream model vocabulary/lexicon files under engine\vision-models\ and engine\voice\models\fixed\ are also
    # exempt only from English dictionary/BPE tokens; our own Portal*/portal-* binaries and every
    # other file/needle remain scanned.
    $vendorEngineNeedle = ('anthr' + 'opic')
    $vendorVocabNeedle = ('chat' + 'gpt')
    $vendorTokenizerRel = 'engine\vision-models\siglip2-base-p16-224.tokenizer.json'
    $vendorLexiconRels = @(
        'engine\voice\models\fixed\lexicon-gb-en.txt',
        'engine\voice\models\fixed\lexicon-us-en.txt'
    )
    # stable-diffusion.dll of the pinned stable-diffusion.cpp release (engine/sdcpp.lock.json, tag master-1206-baf0da0) carries an
    # English word list in its text tokenizer that includes the product name matched by $vendorVocabNeedle. It is upstream
    # vocabulary, not a trace of how this project was built. It is exempt from that one needle only, and only while the file
    # at engine\sdcpp\<flavour>\stable-diffusion.dll has exactly the SHA-256 of the pinned build. A different build of the
    # library, or the same name anywhere else, is scanned in full. When the pin moves, update this hash with it.
    $vendorVocabDllSha256 = @('029DDD4C923E710C2DE1AAD3A667BA0FADF000F7C8E2F3F950A4C555B2D6E9B1')
    $layoutRoot = (Resolve-Path -LiteralPath $Layout).Path.TrimEnd('\') + '\'

    $scanExts = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($e in @('.exe', '.dll', '.winmd', '.pri', '.xml', '.json', '.config', '.manifest', '.resw', '.txt', '.md', '.ps1', '.bat', '.cmd', '.pdb')) {
        $null = $scanExts.Add($e)
    }

    $latin1 = [System.Text.Encoding]::GetEncoding(28591)
    $unicode = [System.Text.Encoding]::Unicode
    $hits = New-Object System.Collections.Generic.List[string]
    $scanned = 0

    foreach ($file in (Get-ChildItem -LiteralPath $layoutRoot -Recurse -File)) {
        if (-not $scanExts.Contains($file.Extension)) { continue }
        $scanned++
        $bytes = [System.IO.File]::ReadAllBytes($file.FullName)
        if ($bytes.Length -eq 0) { continue }

        $s1 = $latin1.GetString($bytes)
        $s16a = if ($bytes.Length -ge 2) { $unicode.GetString($bytes, 0, $bytes.Length - ($bytes.Length % 2)) } else { '' }
        $s16b = if ($bytes.Length -ge 3) { $unicode.GetString($bytes, 1, ($bytes.Length - 1) - (($bytes.Length - 1) % 2)) } else { '' }

        $rel = $file.FullName.Substring($layoutRoot.Length)
        $relEngine = if ($rel.StartsWith('app\', [StringComparison]::OrdinalIgnoreCase)) { $rel.Substring(4) } else { $rel }
        $isUnderEngine = $relEngine.StartsWith('engine\', [StringComparison]::OrdinalIgnoreCase)
        $isOwnHelper = $file.Name.StartsWith('Portal', [StringComparison]::OrdinalIgnoreCase) -or
            $file.Name.StartsWith('portal-', [StringComparison]::OrdinalIgnoreCase)
        $isVendorEngineBinary = $isUnderEngine -and -not $isOwnHelper -and
            ($file.Extension -ieq '.dll' -or $file.Extension -ieq '.exe')
        $isVendorTokenizer = $relEngine.Equals($vendorTokenizerRel, [StringComparison]::OrdinalIgnoreCase)
        $isVendorLexicon = $vendorLexiconRels -contains $relEngine
        $isPinnedSdCppLibrary = $false
        if ($isVendorEngineBinary -and $file.Name -ieq 'stable-diffusion.dll' -and $relEngine -like 'engine\sdcpp\*') {
            $isPinnedSdCppLibrary = $vendorVocabDllSha256 -contains (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        }
        foreach ($needle in $ciNeedles) {
            if ($isVendorEngineBinary -and $needle -eq $vendorEngineNeedle) { continue }
            if ($isVendorTokenizer -and ($needle -eq $vendorEngineNeedle -or $needle -eq $vendorVocabNeedle)) { continue }
            if ($isVendorLexicon -and $needle -eq $vendorEngineNeedle) { continue }
            if ($isPinnedSdCppLibrary -and $needle -eq $vendorVocabNeedle) { continue }
            if ((Test-PackageLeakNeedle $s1 $needle) -or
                (Test-PackageLeakNeedle $s16a $needle) -or
                (Test-PackageLeakNeedle $s16b $needle)) {
                $hits.Add("$($file.Name): matched '$needle'")
            }
        }
        foreach ($needle in $csNeedles) {
            if ($s1.IndexOf($needle, [StringComparison]::Ordinal) -ge 0 -or
                $s16a.IndexOf($needle, [StringComparison]::Ordinal) -ge 0 -or
                $s16b.IndexOf($needle, [StringComparison]::Ordinal) -ge 0) {
                $hits.Add("$($file.Name): matched '$needle'")
            }
        }

        if (-not $AllowPdb -and $file.Extension.Equals('.dll', [StringComparison]::OrdinalIgnoreCase) -and -not $file.Name.Equals('Sentry.dll', [StringComparison]::OrdinalIgnoreCase)) {
            $sentryAttr = 'Sentry.ProjectDirectory'
            if ($s1.IndexOf($sentryAttr, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or
                $s16a.IndexOf($sentryAttr, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or
                $s16b.IndexOf($sentryAttr, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                $hits.Add("$($file.Name): matched '$sentryAttr'")
            }
        }
    }

    if ($hits.Count -gt 0) {
        $detail = ($hits | Select-Object -First 15) -join "`n  - "
        throw "Package cleanliness check failed ($($hits.Count) hit(s) across $scanned files):`n  - $detail"
    }

    return $scanned
}
