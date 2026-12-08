# Verifies Portal Suite App Discovery via UI Automation against the fake host in an isolated temp directory.
# Guards shared UI automation runs with Global\PortalMarathonUiSmokeLock when owner-away.flag is present.
param(
    [string]$BuildDir = (Join-Path (Split-Path -Parent $PSScriptRoot) 'bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64'),
    [string]$OwnerAwayFlag = $env:PORTAL_OWNER_AWAY_FLAG,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
if (-not $Force -and ([string]::IsNullOrWhiteSpace($OwnerAwayFlag) -or -not (Test-Path -LiteralPath $OwnerAwayFlag))) {
    Write-Output "SKIPPED: owner-away flag not active ($OwnerAwayFlag)"
    exit 0
}

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$mutex = [System.Threading.Mutex]::new($false, 'Global\PortalMarathonUiSmokeLock')
$acquired = $false
try {
    try {
        $acquired = $mutex.WaitOne([TimeSpan]::FromMinutes(25))
    } catch [System.Threading.AbandonedMutexException] {
        $acquired = $true
    }
    if (-not $acquired) { throw 'Timed out waiting for Global\PortalMarathonUiSmokeLock.' }

    if (-not (Test-Path -LiteralPath $BuildDir) -or -not (Get-ChildItem -LiteralPath $BuildDir -File)) {
        throw "Build folder missing or empty: $BuildDir"
    }

    $work = Join-Path $env:TEMP ('pah-uia-app-discovery-' + [guid]::NewGuid().ToString('N'))
    $appCopy = Join-Path $work 'app'
    $stateDir = Join-Path $work 'state'
    New-Item -ItemType Directory -Path $appCopy, $stateDir | Out-Null
    Copy-Item -Path (Join-Path $BuildDir '*') -Destination $appCopy -Recurse
    $exe = Join-Path $appCopy 'PortalAIHost.App.exe'
    if (-not (Test-Path -LiteralPath $exe)) { throw "Executable missing in temp copy: $exe" }

    function Get-AppWindow([int]$procId, [int]$timeoutSec = 25) {
        $deadline = (Get-Date).AddSeconds($timeoutSec)
        $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $procId)
        while ((Get-Date) -lt $deadline) {
            $w = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
            if ($w -ne $null -and $w.Current.NativeWindowHandle -ne 0) { return $w }
            Start-Sleep -Milliseconds 300
        }
        throw "No window appeared for process $procId"
    }

    function Find-AllNamed($win, [string]$name) {
        $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
        return $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    }

    function Find-Named($win, [string]$name) {
        $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
        return $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    }

    function Select-Or-Invoke($el, [string]$label) {
        if ($el -eq $null) { throw "UI element not found: $label" }
        $sel = $null
        if ($el.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$sel)) {
            $sel.Select()
            return
        }
        $inv = $null
        if ($el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$inv)) {
            $inv.Invoke()
            return
        }
        throw "Element '$label' supports neither SelectionItemPattern nor InvokePattern"
    }

    function Wait-Named($win, [string]$name, [int]$timeoutSec = 10) {
        $deadline = (Get-Date).AddSeconds($timeoutSec)
        while ((Get-Date) -lt $deadline) {
            $el = Find-Named $win $name
            if ($el -ne $null) { return $el }
            Start-Sleep -Milliseconds 250
        }
        return $null
    }

    function Get-UnnamedControls($win) {
        $types = @('Button', 'CheckBox', 'ComboBox', 'Edit', 'Hyperlink', 'ListItem', 'Slider', 'TabItem', 'MenuItem')
        $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
        $bad = @()
        foreach ($e in $all) {
            $t = $e.Current.ControlType.ProgrammaticName -replace '^ControlType\.', ''
            if ($types -contains $t -and [string]::IsNullOrWhiteSpace($e.Current.Name) -and -not $e.Current.IsOffscreen) {
                $bad += $t
            }
        }
        return $bad
    }

    function Close-App($proc, $win) {
        if ($win -ne $null) {
            try { $win.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() } catch { }
        }
        if (-not $proc.WaitForExit(6000)) {
            Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
            $proc.WaitForExit(3000) | Out-Null
        }
    }

    function Run-Scenario([string[]]$appArgs, [scriptblock]$assertBlock) {
        $proc = Start-Process -FilePath $exe -ArgumentList $appArgs -PassThru -WorkingDirectory $appCopy
        $win = $null
        try {
            $win = Get-AppWindow $proc.Id
            Start-Sleep -Seconds 2
            & $assertBlock $win
        } finally {
            Close-App $proc $win
        }
    }

    $common = @('--offscreen', '--skip-first-run', '--fake=loaded', ('--state-dir=' + $stateDir))

    # 1. Verify Home companion card, navigate to "Apps" via UIA, verify live cards, self-exclusion, and 0 live=false apps.
    Run-Scenario ($common + '--page=home') {
        param($win)
        $homeHeader = Wait-Named $win 'More Portal AI apps'
        if ($homeHeader -eq $null) {
            $names = @($win.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Unique)
            throw "Home companion card title not found. Visible names: $($names -join ' | ')"
        }
        $navApps = Wait-Named $win 'Apps'
        if ($navApps -eq $null) { throw 'Apps navigation item not found' }
        Select-Or-Invoke $navApps 'Apps'

        $subtitle = Wait-Named $win 'Companion Portal apps that work with Portal AI Host on this PC.'
        if ($subtitle -eq $null) { throw 'Apps page subtitle did not appear after selecting Apps nav item' }
        foreach ($expected in @('AI Portal', 'Voice Portal', 'Meeting Portal', 'Files Portal', 'PDF Portal Editor')) {
            if ((Wait-Named $win $expected 5) -eq $null) { throw "Missing live app card: $expected" }
        }
        if ((Wait-Named $win 'Installed · Open AI Portal' 5) -eq $null) { throw 'Expected Installed · Open CTA for AI Portal' }
        foreach ($storeApp in @('Voice Portal', 'Meeting Portal', 'Files Portal', 'PDF Portal Editor')) {
            if ((Wait-Named $win "Get $storeApp free in the Microsoft Store" 5) -eq $null) {
                $btns = @($win.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) | ForEach-Object { $_.Current.Name })
                throw "Expected Store CTA for $storeApp. Buttons: $($btns -join ' | ')"
            }
        }

        foreach ($hidden in @('Media Studio', 'Music Portal', 'PDF Portal Takeoff', 'Portal Plans')) {
            if ((Find-Named $win $hidden) -ne $null) { throw "Non-live app appeared in UI: $hidden" }
        }
        if ((Find-Named $win 'Get Portal AI Host free in the Microsoft Store') -ne $null) {
            throw 'Self app Portal AI Host appeared as install target'
        }
        $unnamed = Get-UnnamedControls $win
        if ($unnamed.Count -gt 0) { throw "Unnamed visible controls on Apps page: $($unnamed -join ', ')" }
        Write-Output 'PASS 1: Home companion card + Apps nav page (5 live cards, 0 live=false, self excluded, 0 unnamed controls)'
    }

    # 2. Verify contextual suggestion on TryIt page and dismiss it via UIA.
    Run-Scenario ($common + '--page=tryit') {
        param($win)
        $dismissBtn = Wait-Named $win 'Dismiss suggestion for AI Portal'
        if ($dismissBtn -eq $null) { throw 'Expected contextual suggestion for AI Portal on Try it page' }
        Select-Or-Invoke $dismissBtn 'Dismiss suggestion for AI Portal'
        Start-Sleep -Milliseconds 600
        if ((Find-Named $win 'Dismiss suggestion for AI Portal') -ne $null) {
            throw 'Contextual suggestion remained visible after dismissal'
        }
        Write-Output 'PASS 2: Contextual suggestion displayed and dismissed on Try it page'
    }

    # 3. Verify dismissal persisted across app restart.
    Run-Scenario ($common + '--page=tryit') {
        param($win)
        $promptBox = Wait-Named $win 'Your question'
        if ($promptBox -eq $null) { throw 'Try it page did not load on restart' }
        Start-Sleep -Milliseconds 500
        if ((Find-Named $win 'Dismiss suggestion for AI Portal') -ne $null) {
            throw 'Dismissed contextual suggestion reappeared after restart'
        }
        Write-Output 'PASS 3: Contextual dismissal persisted across restart'
    }

    $leftover = Get-CimInstance Win32_Process -Filter "Name='PortalAIHost.App.exe'" -ErrorAction SilentlyContinue |
        Where-Object { $_.ExecutablePath -and ($_.ExecutablePath -like "$appCopy*") }
    $leftCount = @($leftover).Count
    if ($leftCount -ne 0) { throw "Leftover PortalAIHost.App.exe processes: $leftCount" }
    Write-Output "LEFTOVER_PROCS=$leftCount"
    Write-Output 'UIA APP DISCOVERY PASS'
} finally {
    if ($work -and $work.StartsWith($env:TEMP, [StringComparison]::OrdinalIgnoreCase) -and (Test-Path -LiteralPath $work)) {
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    }
    if ($acquired) {
        try { $mutex.ReleaseMutex() } catch { }
    }
    $mutex.Dispose()
}
