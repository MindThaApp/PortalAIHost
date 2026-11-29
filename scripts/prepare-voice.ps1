<#
.SYNOPSIS
  Makes engine\voice ready for packaging: the voice helper built from this repo's source, plus the pinned speech models.
.DESCRIPTION
  Called by build-portable.ps1 and build-msix.ps1. No download pin for the helper is needed: it is compiled from
  src\Portal.AiHost.VoiceServer by build-voice.ps1 when engine\voice\portal-voice-server.exe is missing (or -Rebuild).
  The models are fetched by fetch-voice.ps1 -Models into engine\voice\models, which the packagers copy with the helper
  and the host reads from the install folder. The helper is built first because build-voice.ps1 replaces engine\voice.
#>
[CmdletBinding()]
param([switch]$Rebuild)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$voice = Join-Path (Split-Path -Parent $here) 'engine\voice'
if ($Rebuild -or -not (Test-Path (Join-Path $voice 'portal-voice-server.exe'))) {
    & (Join-Path $here 'build-voice.ps1')
}
& (Join-Path $here 'fetch-voice.ps1') -Models -ModelRoot (Join-Path $voice 'models')
