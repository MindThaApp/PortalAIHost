<#
Page-content check for a built app folder: starts the app off-screen once per page
(own temp data root, no focus, no input), counts the UI Automation elements in its window
and fails when a page has only the title bar (a window that opened without its pages).
Usage: scripts\Test-PagesLoad.ps1 -Exe <path to PortalAIHost.App.exe> [-MinElements 35]
Exit code 0 = every page has content, 1 = at least one page is empty or the app exited.
#>
param([Parameter(Mandatory)][string]$Exe, [int]$MinElements = 35)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$required = 'Home', 'Models', 'Settings', 'About'   # navigation entries every working window shows
$bad = 0
foreach ($pg in 'home', 'models', 'apps', 'tryit', 'settings', 'about') {
    $root = Join-Path $env:TEMP ('pgchk-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory $root | Out-Null
    '{"FirstRunDone":true,"Appearance":{"Theme":"Dark","Material":"Solid","Motion":"Off"}}' | Set-Content (Join-Path $root 'app-state.json')
    $p = Start-Process $Exe -ArgumentList '--offscreen', '--no-activate', '--fake=loaded', "--data-root=$root", "--page=$pg" -PassThru
    $null = $p.Handle
    $res = 'FAIL no window'
    try {
        $end = (Get-Date).AddSeconds(30); $win = $null
        while ((Get-Date) -lt $end -and -not $p.HasExited) {
            Start-Sleep 2
            $c = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id)
            $w = [Windows.Automation.AutomationElement]::RootElement.FindAll([Windows.Automation.TreeScope]::Children, $c)
            if ($w.Count -gt 0) { $win = $w[0]; Start-Sleep 6; break }
        }
        if ($p.HasExited) { $res = "FAIL exited with code $($p.ExitCode)" }
        elseif ($win) {
            $all = $win.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition)
            $names = @(foreach ($e in $all) { $e.Current.Name })
            $missing = @($required | Where-Object { $names -notcontains $_ })
            if ($all.Count -lt $MinElements) { $res = "FAIL only $($all.Count) elements (min $MinElements)" }
            elseif ($missing.Count) { $res = "FAIL navigation missing: $($missing -join ', ')" }
            else { $res = "ok $($all.Count) elements" }
        }
    } finally {
        if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }
        $null = $p.WaitForExit(8000)
        Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
    }
    if ($res -like 'FAIL*') { $bad++ }
    "{0,-9} {1}" -f $pg, $res
}
if ($bad) { "$bad page(s) failed"; exit 1 }
'all pages have content'
