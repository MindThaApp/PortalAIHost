<#
Contrast check: starts the app off-screen and reads the real pixels of every visible text and icon on every page, menu and dialog.
Matrix: app Dark and app Light, each under a simulated Light Windows and Dark Windows, with live theme switches in every run.
Text needs 4.5:1, icons and large text 3:1; a grey surface of the other theme fails too. Disabled controls are listed, not failed.

Use:  powershell -NoProfile -File run-contrast-check.ps1 -Exe <own copy>\PortalAIHost.App.exe [-Out <folder for the full reports and pictures>] [-Only <part of a case name>]
Run it on a desktop nobody is using. It stops only the processes it started and removes only the data folders it made.
#>
param(
  [Parameter(Mandatory = $true)][string]$Exe,
  [string]$Out = "",
  [string]$Only = "",
  [int]$TimeoutSeconds = 600,
  [int]$ShowFailures = 12
)
$ErrorActionPreference = "Stop"
$bad = $false
foreach ($case in @(
    @{ Theme = "Dark"; Windows = "light" },
    @{ Theme = "Dark"; Windows = "dark" },
    @{ Theme = "Light"; Windows = "light" },
    @{ Theme = "Light"; Windows = "dark" })) {
  $name = "app-$($case.Theme)-windows-$($case.Windows)".ToLowerInvariant()
  if ($Only -and $name -notlike "*$Only*") { continue }
  $root = Join-Path $env:TEMP ("contrast-check-" + [guid]::NewGuid().ToString("N").Substring(0, 8))
  New-Item -ItemType Directory $root | Out-Null
  '{"FirstRunDone":true,"LastSeenVersion":"1.0.12","Appearance":{"Theme":"' + $case.Theme + '","Material":"Solid","Motion":"Off"}}' | Set-Content (Join-Path $root "app-state.json")
  $report = Join-Path $root "contrast.txt"
  $p = Start-Process $Exe -ArgumentList "--offscreen", "--no-activate", "--fake=loaded", "--data-root=$root", "--windows-theme=$($case.Windows)", "--contrast-check" -PassThru
  $null = $p.Handle
  try {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline -and -not (Test-Path $report) -and -not $p.HasExited) { Start-Sleep -Seconds 2 }
  } finally { if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force; $null = $p.WaitForExit(8000) } }
  if (Test-Path $report) {
    $lines = Get-Content $report -Encoding UTF8
    $lines | Where-Object { $_ -like "FAIL *" -or $_ -like "CHECK STOPPED*" } | Select-Object -First $ShowFailures | ForEach-Object { "  $_" }
    "$name : $($lines[-2]) $($lines[-1])"
    if ($lines[-1] -ne "CONTRAST PASS") { $bad = $true }
    if ($Out) {
      New-Item -ItemType Directory -Force $Out | Out-Null
      $lines | Set-Content (Join-Path $Out "$name.txt") -Encoding UTF8
      $pictures = New-Item -ItemType Directory -Force (Join-Path $Out $name)
      Get-ChildItem (Join-Path $root "contrast-pictures") -Filter *.png -ErrorAction SilentlyContinue | Copy-Item -Destination $pictures
    }
  } else { "$name : NO REPORT"; $bad = $true }
  if ($root -like "*\contrast-check-*") { Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($bad) { "CONTRAST-CHECK FAILED"; exit 1 }
"CONTRAST-CHECK OK"
exit 0
