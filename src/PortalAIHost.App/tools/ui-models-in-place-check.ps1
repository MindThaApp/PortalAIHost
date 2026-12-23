# UI Automation smoke verification for linked models, Copy into Host's folder, and missing relink/remove UI.
# Usage (Windows PowerShell): .\ui-models-in-place-check.ps1 -BuildDir <bin\x64\Debug\...\win-x64>
param(
    [Parameter(Mandatory)][string]$BuildDir
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'window-test-guard.ps1')
Assert-WindowTestSession
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

if (-not (Test-Path -LiteralPath $BuildDir) -or -not (Get-ChildItem -LiteralPath $BuildDir -File)) {
    throw "Build folder missing or empty: $BuildDir"
}

$work = Join-Path $env:TEMP ('portalaihost-uicheck-linked-' + [guid]::NewGuid().ToString('n').Substring(0, 8))
$null = New-Item -ItemType Directory -Path $work -Force
Copy-Item -Path (Join-Path $BuildDir '*') -Destination $work -Recurse

function Wait-Window([int]$procId, [int]$timeoutSec = 25) {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $procId)
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        $win = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
        if ($win) { return $win }
        Start-Sleep -Milliseconds 300
    }
    throw "No window for process $procId"
}

function Get-AllProcessElements([int]$procId) {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $procId)
    $wins = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
    $all = @()
    foreach ($w in $wins) {
        $all += $w
        $all += $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    }
    return $all
}

function Find-ByName([int]$procId, [string]$name) {
    foreach ($el in (Get-AllProcessElements $procId)) {
        if ($el.Current.Name -eq $name) { return $el }
    }
    return $null
}

function Find-MatchingName([int]$procId, [string]$pattern) {
    $hits = @()
    foreach ($el in (Get-AllProcessElements $procId)) {
        $n = $el.Current.Name
        if ($n -and ($n -match $pattern)) { $hits += $n }
    }
    return $hits
}

function Wait-UntilMatches([int]$procId, [string]$pattern, [int]$timeoutSec = 10) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        $hits = @(Find-MatchingName $procId $pattern)
        if ($hits.Count -gt 0) { return $hits }
        Start-Sleep -Milliseconds 250
    }
    return @()
}

function Unnamed-Controls($win) {
    $types = @([System.Windows.Automation.ControlType]::Button,
               [System.Windows.Automation.ControlType]::TextBox,
               [System.Windows.Automation.ControlType]::CheckBox,
               [System.Windows.Automation.ControlType]::ComboBox)
    $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    $bad = @()
    foreach ($e in $all) {
        $t = $e.Current.ControlType
        if ($types -contains $t -and [string]::IsNullOrWhiteSpace($e.Current.Name) -and -not $e.Current.IsOffscreen) {
            $bad += ("{0} (id='{1}', class='{2}')" -f $t.ProgrammaticName, $e.Current.AutomationId, $e.Current.ClassName)
        }
    }
    return $bad
}

function Close-App($proc, $win) {
    if ($win) {
        try {
            $wp = $win.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
            $wp.Close()
        } catch {}
    }
    if (-not $proc.WaitForExit(6000)) {
        $cmd = (Get-CimInstance Win32_Process -Filter "ProcessId=$($proc.Id)").CommandLine
        if ($cmd -and (($cmd -replace '/', '\') -like ("*" + $work + "*"))) { Stop-Process -Id $proc.Id -Force }
    }
}

$exe = Join-Path $work 'PortalAIHost.App.exe'
$proc = $null
$win = $null

try {
    $proc = Start-Process -FilePath $exe -ArgumentList @('--offscreen', '--skip-first-run', '--no-activate', '--fake=linked', '--page=models') -PassThru -WorkingDirectory $work
    $win = Wait-Window $proc.Id

    # Wait for the linked scenario models to bind and render.
    $qwen = @(Wait-UntilMatches $proc.Id '^Qwen 2\.5 72B Linked$' 12)
    if ($qwen.Count -eq 0) { throw "Missing expected model 'Qwen 2.5 72B Linked' in UIA tree." }

    $linkedBadge = @(Find-MatchingName $proc.Id '^Linked$')
    if ($linkedBadge.Count -eq 0) { throw "Missing 'Linked' status badge in UIA tree." }

    $storeSource = @(Find-MatchingName $proc.Id '^From Store Host$')
    if ($storeSource.Count -eq 0) { throw "Missing 'From Store Host' source pill in UIA tree." }

    $missingRow = @(Wait-UntilMatches $proc.Id '^Missing Linked Model$' 8)
    if ($missingRow.Count -eq 0) { throw "Missing expected row 'Missing Linked Model' in UIA tree." }

    $missingBadge = @(Find-MatchingName $proc.Id '^Missing, relink or remove$')
    if ($missingBadge.Count -eq 0) { throw "Missing 'Missing, relink or remove' state in UIA tree." }

    $relinkBtn = @(Find-MatchingName $proc.Id '^Relink\.\.\.$|^Relink Missing Linked Model$')
    if ($relinkBtn.Count -eq 0) { throw "Missing Relink button in UIA tree." }

    $removeBtn = @(Find-MatchingName $proc.Id '^Remove$|^Stop using Missing Linked Model$|^Remove Missing Linked Model$')
    if ($removeBtn.Count -eq 0) { throw "Missing Remove button on missing row in UIA tree." }

    $addBtn = Find-ByName $proc.Id 'Add model'
    if (-not $addBtn) {
        $addHits = @(Find-MatchingName $proc.Id 'Add model')
        if ($addHits.Count -eq 0) { throw "Missing 'Add model' button in UIA tree." }
    }

    $badBefore = @(Unnamed-Controls $win)

    # Open the "More actions" flyout on the first installed linked row and verify the explicit copy option with exact GB size.
    $moreBtn = Find-ByName $proc.Id 'More actions'
    if (-not $moreBtn) { throw "Missing 'More actions' button in UIA tree." }
    $invoke = $moreBtn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $invoke.Invoke()

    $copyHits = @(Wait-UntilMatches $proc.Id '^Copy into Host''s folder \(.+B\)$' 8)
    if ($copyHits.Count -eq 0) {
        throw "Missing explicit 'Copy into Host''s folder (...)' menu item after opening 'More actions' flyout."
    }

    Write-Output ("LINKED_MODEL={0}" -f $qwen[0])
    Write-Output ("LINKED_BADGE={0}" -f $linkedBadge[0])
    Write-Output ("SOURCE_BADGE={0}" -f $storeSource[0])
    Write-Output ("MISSING_ROW={0}" -f $missingRow[0])
    Write-Output ("MISSING_BADGE={0}" -f $missingBadge[0])
    Write-Output ("RELINK_BTN={0}" -f ($relinkBtn -join '; '))
    Write-Output ("REMOVE_BTN={0}" -f ($removeBtn -join '; '))
    Write-Output ("COPY_MENU_ITEM={0}" -f $copyHits[0])
    Write-Output ("UNNAMED_PREEXISTING_HEADER_CONTROLS={0}" -f $badBefore.Count)
    Write-Output "UIA_PASS=True"
} finally {
    if ($proc) { Close-App $proc $win }
    $left = Get-CimInstance Win32_Process | Where-Object { $_.CommandLine -and (($_.CommandLine -replace '/', '\') -like ("*" + $work + "*")) }
    foreach ($p in $left) { Stop-Process -Id $p.ProcessId -Force }
    Write-Output ("INSTANCES_LEFT={0}" -f @($left).Count)
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
