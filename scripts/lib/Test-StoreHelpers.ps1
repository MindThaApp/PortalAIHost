# Store package prerequisites for the x64 slice: the helper programs and model files a Store package advertises.
# Dot-sourced by build-msix.ps1 (and by its tests). Read-only: it only looks at files and returns what is missing.

# Returns one message per missing item (empty when everything is there). Each message names the file and the script
# that makes it. -Check picks the groups: upscale, vision, ffmpeg, voice (default all).
function Get-MissingStoreHelpers {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Repo,
        [string[]]$Check = @('upscale', 'vision', 'ffmpeg', 'voice'),
        [switch]$PlaceholderIdentity
    )
    $missing = [System.Collections.Generic.List[string]]::new()
    $engine = Join-Path $Repo 'engine'

    if ($Check -contains 'upscale') {
        if (-not (Test-Path (Join-Path $engine 'upscale\portal-upscale.exe'))) {
            $missing.Add('engine\upscale\portal-upscale.exe is missing (run scripts\build-upscale.ps1).')
        }
        $cat = Join-Path $Repo 'catalogue'
        if (-not (Test-Path (Join-Path $cat 'catalogue-upscale.json'))) {
            $missing.Add('catalogue\catalogue-upscale.json is missing: upscaling would have no models (sign the list with scripts\sign-catalogue.ps1).')
        }
        # Without a signature the host ignores the list. The dry run may lack signatures, as for the main catalogue.
        elseif (-not $PlaceholderIdentity -and -not (Test-Path (Join-Path $cat 'catalogue-upscale.json.sig'))) {
            $missing.Add('catalogue\catalogue-upscale.json.sig is missing: the host would ignore the upscale model list (run scripts\sign-catalogue.ps1).')
        }
    }

    if ($Check -contains 'vision') {
        if (-not (Test-Path (Join-Path $engine 'vision\portal-vision.exe'))) {
            $missing.Add('engine\vision\portal-vision.exe is missing (run scripts\build-vision.ps1).')
        }
        # Only the models whose licence is cleared are packed in a Store package (the others are left out on purpose).
        $lockPath = Join-Path $engine 'vision.lock.json'
        if (Test-Path $lockPath) {
            $vl = Get-Content -Raw $lockPath | ConvertFrom-Json
            foreach ($m in @($vl.models)) {
                $review = if ($m.PSObject.Properties['licence_review']) { "$($m.licence_review)" } else { '' }
                if ("$($m.licence_class)" -ne 'commercial_ok' -or ($review -ne '' -and $review -ne 'cleared')) { continue }
                $files = @("$($m.file)")
                if ($m.PSObject.Properties['parts']) { $files += @($m.parts | ForEach-Object { "$($_.file)" }) }
                foreach ($f in $files) {
                    if (-not (Test-Path -LiteralPath (Join-Path $engine "vision-models\$f"))) {
                        $missing.Add("engine\vision-models\$f is missing (run scripts\fetch-vision.ps1).")
                    }
                }
            }
        }
        else { $missing.Add('engine\vision.lock.json is missing.') }
    }

    if ($Check -contains 'ffmpeg') {
        $ffLockPath = Join-Path $engine 'ffmpeg.lock.json'
        $ffDir = Join-Path $engine 'ffmpeg'
        $ffLock = if (Test-Path $ffLockPath) { Get-Content -Raw $ffLockPath | ConvertFrom-Json } else { $null }
        $ffBuild = if ($ffLock) { $ffLock.builds | Where-Object { $_.flavour -eq 'x64' } } else { $null }
        $marker = Join-Path $ffDir '.engine-fetch'
        if (-not $ffBuild) { $missing.Add('engine\ffmpeg.lock.json has no x64 build entry.') }
        elseif (-not (Test-Path $marker) -or (Get-Content -Raw $marker).Trim() -ne "$($ffLock.tag) $($ffBuild.sha256)") {
            $missing.Add('engine\ffmpeg is missing or does not match engine\ffmpeg.lock.json (run scripts\fetch-ffmpeg.ps1).')
        }
        foreach ($n in 'ffmpeg.exe', 'ffprobe.exe') {
            if (-not (Test-Path (Join-Path $ffDir $n))) { $missing.Add("engine\ffmpeg\$n is missing (run scripts\fetch-ffmpeg.ps1).") }
        }
    }

    if ($Check -contains 'voice') {
        if (-not (Test-Path (Join-Path $engine 'voice\portal-voice-server.exe'))) {
            $missing.Add('engine\voice\portal-voice-server.exe is missing (run scripts\build-voice.ps1).')
        }
    }
    $missing.ToArray()
}

# Applies the policy. Store: throws one error listing everything missing, unless -AllowMissingHelpers (a dry run
# only, enforced by the caller), which turns the list into warnings. Not Store: warnings only.
function Assert-StoreHelpers {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Repo,
        [switch]$Store,
        [switch]$PlaceholderIdentity,
        [switch]$AllowMissingHelpers,
        [string[]]$Check = @('upscale', 'vision', 'ffmpeg', 'voice')
    )
    $missing = @(Get-MissingStoreHelpers -Repo $Repo -Check $Check -PlaceholderIdentity:$PlaceholderIdentity)
    if ($missing.Count -eq 0) { return }
    if ($Store -and -not $AllowMissingHelpers) {
        throw ("Store build: the package would ship without features it advertises. Missing:`n  - " + ($missing -join "`n  - "))
    }
    foreach ($m in $missing) { Write-Warning "$m This package will lack that feature." }
}
