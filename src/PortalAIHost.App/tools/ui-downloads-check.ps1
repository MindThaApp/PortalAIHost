# Automated UIA test for Home downloads chip, Models > Downloads tab, queue reorder, cancel Keep/Delete confirm, and external read-only "Stop using".
# Optional -OwnerAwayFlag skips running unless the flag file exists (or -Force is passed); holds Global\PortalMarathonUiSmokeLock ONLY during the UI run.
param(
    [Parameter(Mandatory)][string]$BuildDir,
    [string]$OutDir = "",
    [string]$OwnerAwayFlag = $env:PORTAL_OWNER_AWAY_FLAG,
    [switch]$Force
)
$ErrorActionPreference = 'Stop'

if (-not $Force -and $OwnerAwayFlag -and -not (Test-Path -LiteralPath $OwnerAwayFlag)) {
    throw "Owner-away flag not found at $OwnerAwayFlag; refusing to run UIA test while owner may be at PC."
}

if (-not (Test-Path -LiteralPath $BuildDir) -or -not (Get-ChildItem -LiteralPath $BuildDir -File)) {
    throw "Build folder missing or empty: $BuildDir"
}

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$work = Join-Path $env:TEMP ("portalaihost-uidownloads-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
Copy-Item -Path (Join-Path $BuildDir '*') -Destination $work -Recurse
$exe = Join-Path $work 'PortalAIHost.App.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "No exe in copy: $exe" }

function Get-Win([int]$procId, [int]$timeoutSec = 25) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $procId)
    while ((Get-Date) -lt $deadline) {
        $w = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
        if ($w -ne $null -and $w.Current.NativeWindowHandle -ne 0) { return $w }
        Start-Sleep -Milliseconds 300
    }
    throw "No window for process $procId"
}

function Find-Named($root, [string]$name) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Find-ByAutomationId($root, [string]$id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Wait-For($root, [scriptblock]$finder, [string]$desc, [int]$timeoutSec = 15) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        $el = & $finder $root
        if ($el -ne $null) { return $el }
        Start-Sleep -Milliseconds 250
    }
    throw "Timed out waiting for: $desc"
}

function Invoke-El($el, [string]$desc) {
    if ($el -eq $null) { throw "Element null for $desc" }
    $p = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $p.Invoke()
}

function Expand-Or-Invoke($el, [string]$desc) {
    if ($el -eq $null) { throw "Element null for $desc" }
    try {
        $p = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        $p.Invoke()
        return
    } catch { }
    $ep = $el.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $ep.Expand()
}

function Close-Window($proc, $win) {
    try { $win.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() } catch { }
    if (-not $proc.WaitForExit(6000)) {
        $cmd = (Get-CimInstance Win32_Process -Filter "ProcessId=$($proc.Id)").CommandLine
        if ($cmd -and (($cmd -replace '/', '\') -like ("*" + $work + "*"))) { Stop-Process -Id $proc.Id -Force }
    }
}

$mutex = New-Object System.Threading.Mutex($false, 'Global\PortalMarathonUiSmokeLock')
$locked = $false
$proc = $null
$win = $null
$results = @()

try {
    try {
        $locked = $mutex.WaitOne([TimeSpan]::FromMinutes(10))
    } catch [System.Threading.AbandonedMutexException] {
        $locked = $true
    }
    if (-not $locked) { throw "Could not acquire Global\PortalMarathonUiSmokeLock" }

    $appArgs = @('--offscreen', '--no-activate', '--skip-first-run', '--fake=downloadsqueue')
    if ($OutDir -ne "") {
        New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
        $shotDir = Join-Path $work 'shots'
        New-Item -ItemType Directory -Force -Path $shotDir | Out-Null
        $appArgs += ('--shot-dir=' + $shotDir)
    }

    $proc = Start-Process -FilePath $exe -ArgumentList $appArgs -PassThru -WorkingDirectory $work
    $win = Get-Win $proc.Id

    # 1. Verify Home downloads chip and absence of Home download controls
    $chip = Wait-For $win { param($r) Find-ByAutomationId $r 'HomeDownloadsChip' } 'HomeDownloadsChip'
    if ($chip.Current.Name -notlike '*downloading*') {
        throw "Expected HomeDownloadsChip name to contain 'downloading', got '$($chip.Current.Name)'"
    }
    $results += "HomeChip: '$($chip.Current.Name)'"

    $homeDlBtn = Find-Named $win 'Download'
    if ($homeDlBtn -ne $null -and -not $homeDlBtn.Current.IsOffscreen) {
        throw "Unexpected Download button visible on Home page"
    }
    $results += "HomeDownloadControlsRemoved: OK"

    # 2. Click Home downloads chip -> navigates directly to Models > Downloads
    Invoke-El $chip 'HomeDownloadsChip'
    Start-Sleep -Seconds 2
    $pauseAll = Find-Named $win 'Pause all'
    if ($pauseAll -eq $null) { $pauseAll = Find-ByAutomationId $win 'ModelsPauseAllBtn' }
    if ($pauseAll -eq $null) {
        $names = ($win.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { "$($_.Current.ControlType.ProgrammaticName):Name='$($_.Current.Name)':Id='$($_.Current.AutomationId)'" }) -join "`n"
        throw "ModelsPauseAllBtn not found. UIA tree:`n$names"
    }
    $resumeAll = Wait-For $win { param($r) $e = Find-Named $r 'Resume all'; if ($e -eq $null) { Find-ByAutomationId $r 'ModelsResumeAllBtn' } else { $e } } 'ModelsResumeAllBtn'
    $results += "NavigatedToDownloadsTab: OK"

    # 3. Verify queue items and reorder button (Move 8B up)
    $moveUp8b = Wait-For $win { param($r) Find-Named $r 'Move 8B model (small) up in queue' } 'Move 8B up button'
    Invoke-El $moveUp8b 'Move 8B up'
    [void](Wait-For $win { param($r) Find-Named $r 'Move 14B model (medium) up in queue' } 'Move 14B up button after reorder')
    $results += "QueueReorderUp: OK"

    # 4. Pause all & Resume all (while 8B is still in queue)
    if ($pauseAll.Current.IsEnabled) {
        Invoke-El $pauseAll 'Pause all'
        Start-Sleep -Milliseconds 600
        if (-not $resumeAll.Current.IsEnabled) { throw "Resume all stayed disabled after Pause all" }
        Invoke-El $resumeAll 'Resume all'
        Start-Sleep -Milliseconds 600
    } elseif ($resumeAll.Current.IsEnabled) {
        Invoke-El $resumeAll 'Resume all'
        Start-Sleep -Milliseconds 600
        if (-not $pauseAll.Current.IsEnabled) { throw "Pause all stayed disabled after Resume all" }
        Invoke-El $pauseAll 'Pause all'
        Start-Sleep -Milliseconds 600
    } else {
        throw "Both Pause all and Resume all were disabled while queue has active/paused items"
    }
    $results += "PauseAllResumeAll: OK"

    # 5. Verify Cancel confirmation dialog options (Delete default + Keep)
    $cancel8b = Wait-For $win { param($r) Find-Named $r 'Stop downloading 8B model (small)' } 'Cancel 8B download button'
    Invoke-El $cancel8b 'Cancel 8B download'
    $deleteBtn = Wait-For $win { param($r) Find-Named $r 'Delete' } 'Cancel confirm Delete button'
    $keepBtn = Wait-For $win { param($r) Find-Named $r 'Keep' } 'Cancel confirm Keep button'
    $confirmText = Wait-For $win {
        param($r)
        $all = $r.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))
        foreach ($t in $all) {
            if ($t.Current.Name -like 'Delete the partly downloaded file*') { return $t }
        }
        return $null
    } 'Cancel confirm prompt body'
    $results += "CancelConfirmPrompt: '$($confirmText.Current.Name)'"

    # Click Keep -> partial file kept
    Invoke-El $keepBtn 'Keep partial file'
    Start-Sleep -Milliseconds 600
    [void](Wait-For $win { param($r) Find-Named $r 'Delete partial file for 8B model (small)' } 'Kept partial file Delete button')
    $results += "CancelKeepPartialKept: OK"

    # 6. Switch to Browse tab and verify Host-downloaded vs External read-only "Stop using"
    $browseTab = Wait-For $win { param($r) Find-ByAutomationId $r 'ModelsBrowseTab' } 'ModelsBrowseTab'
    Invoke-El $browseTab 'ModelsBrowseTab'
    Start-Sleep -Milliseconds 600

    $menuItemCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::MenuItem)
    $getMenuItems = {
        $items = @($win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $menuItemCond))
        if ($items.Count -eq 0) {
            $items = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Descendants, $menuItemCond))
        }
        return ,$items
    }

    # 6a. Check Host-downloaded model menu offers Delete model ("Remove <name>")
    $searchBox = Wait-For $win { param($r) Find-Named $r 'Search models' } 'Search models TextBox'
    $searchBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('3B model')
    Start-Sleep -Milliseconds 500
    $hostMoreBtn = Wait-For $win {
        param($r)
        $btns = $r.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'More actions')))
        foreach ($b in $btns) {
            try {
                $sip = $b.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern)
                if ($sip -ne $null) { $sip.ScrollIntoView(); Start-Sleep -Milliseconds 100 }
            } catch { }
            $rect = $b.Current.BoundingRectangle
            if (-not $rect.IsEmpty -and -not [double]::IsInfinity($rect.Width) -and $rect.Width -gt 0) { return $b }
        }
        return $null
    } 'Host model More actions button'
    Expand-Or-Invoke $hostMoreBtn 'Host model More actions menu'
    Start-Sleep -Milliseconds 450
    $hostItems = & $getMenuItems
    $delItem = $hostItems | Where-Object { $_.Current.Name -like 'Delete model*' -or $_.Current.Name -like 'Remove *' } | Select-Object -First 1
    if ($delItem -eq $null) {
        $names = ($hostItems | ForEach-Object { $_.Current.Name }) -join ', '
        throw "Did not find host-downloaded model 'Delete model' menu item (saw [$names])"
    }
    $results += "HostManagedDeleteModelPresent: OK"

    # 6b. Filter by SearchText to isolate the external model ("llama3.2"), then check its More actions menu offers ONLY "Stop using"
    $searchBox = Wait-For $win { param($r) Find-Named $r 'Search models' } 'Search models TextBox'
    $searchBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('llama3.2')
    Start-Sleep -Milliseconds 600
    $extMoreBtn = Wait-For $win {
        param($r)
        $btns = $r.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'More actions')))
        foreach ($b in $btns) {
            try {
                $sip = $b.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern)
                if ($sip -ne $null) { $sip.ScrollIntoView(); Start-Sleep -Milliseconds 100 }
            } catch { }
            $rect = $b.Current.BoundingRectangle
            if (-not $rect.IsEmpty -and -not [double]::IsInfinity($rect.Width) -and $rect.Width -gt 0) { return $b }
        }
        return $null
    } 'External model More actions button'
    Expand-Or-Invoke $extMoreBtn 'External model More actions menu'
    Start-Sleep -Milliseconds 450
    $extItems = & $getMenuItems
    $stopItem = $extItems | Where-Object { $_.Current.Name -like 'Stop using*' } | Select-Object -First 1
    $extDelItem = $extItems | Where-Object { $_.Current.Name -like 'Delete model*' -or $_.Current.Name -like 'Remove *' } | Select-Object -First 1
    if ($stopItem -eq $null) {
        $names = ($extItems | ForEach-Object { $_.Current.Name }) -join ', '
        throw "Did not find external model 'Stop using' menu item (saw [$names])"
    }
    if ($extDelItem -ne $null) {
        throw "External model menu showed Delete model / Remove alongside Stop using!"
    }
    $results += "ExternalReadOnlyStopUsingOnly: OK"
}
finally {
    if ($win -ne $null) { Close-Window $proc $win }
    elseif ($proc -ne $null -and -not $proc.HasExited) {
        $cmd = (Get-CimInstance Win32_Process -Filter "ProcessId=$($proc.Id)").CommandLine
        if ($cmd -and (($cmd -replace '/', '\') -like ("*" + $work + "*"))) { Stop-Process -Id $proc.Id -Force }
    }
    if ($locked) {
        try { $mutex.ReleaseMutex() } catch { }
    }
    $mutex.Dispose()
    $left = Get-CimInstance Win32_Process | Where-Object { $_.CommandLine -and (($_.CommandLine -replace '/', '\') -like ("*" + $work + "*")) }
    $results += "instances left: $(@($left).Count)"
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
    $results | ForEach-Object { Write-Output $_ }
}
