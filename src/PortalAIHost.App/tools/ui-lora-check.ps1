# Automated off-screen UIA smoke test for Models > LoRAs filter chip (read-only) and Fast (Lightning) toggle.
# Refuses to run if owner-away.flag is missing (unless -Force is passed); holds Global\PortalMarathonUiSmokeLock ONLY during the UI run.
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

$work = Join-Path $env:TEMP ("portalaihost-uilora-" + [guid]::NewGuid().ToString('N'))
$stateDir = Join-Path $work 'state'
New-Item -ItemType Directory -Path $work, $stateDir | Out-Null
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

function Wait-For($root, [scriptblock]$finder, [string]$desc, [int]$timeoutSec = 15) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        $el = & $finder $root
        if ($el -ne $null) { return $el }
        Start-Sleep -Milliseconds 250
    }
    throw "Timed out waiting for: $desc"
}

function Toggle-El($el, [string]$desc) {
    if ($el -eq $null) { throw "Element null for $desc" }
    try {
        $tp = $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        $tp.Toggle()
        return
    } catch { }
    $ip = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $ip.Invoke()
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

    $appArgs = @('--offscreen', '--no-activate', '--skip-first-run', '--fake=loralightning', '--page=models', "--state-dir=$stateDir")
    if ($OutDir -ne "") {
        New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
        $shotDir = Join-Path $work 'shots'
        New-Item -ItemType Directory -Force -Path $shotDir | Out-Null
        $appArgs += ('--shot-dir=' + $shotDir)
    }

    $proc = Start-Process -FilePath $exe -ArgumentList $appArgs -PassThru -WorkingDirectory $work
    $win = Get-Win $proc.Id

    # 1. Verify and click the LoRAs filter chip
    $loraChip = Wait-For $win { param($r) Find-Named $r 'LoRAs' } 'LoRAs filter chip'
    Toggle-El $loraChip 'LoRAs filter chip'
    Start-Sleep -Milliseconds 600

    # 2. Verify read-only discovered LoRA row appears with Read-only badge and no Download/Remove actions
    $loraTitle = Wait-For $win { param($r) Find-Named $r 'sdxl_lightning_4step_lora' } 'Discovered LoRA row title'
    $readOnlyBadge = Wait-For $win { param($r) Find-Named $r 'Read-only' } 'LoRA Read-only badge'
    $dlBtn = Find-Named $win 'Download sdxl_lightning_4step_lora'
    if ($dlBtn -ne $null -and -not $dlBtn.Current.IsOffscreen) {
        throw "Unexpected Download button visible for read-only LoRA row"
    }
    $rmBtn = Find-Named $win 'Remove sdxl_lightning_4step_lora'
    if ($rmBtn -ne $null -and -not $rmBtn.Current.IsOffscreen) {
        throw "Unexpected Remove button visible for read-only LoRA row"
    }
    $results += "LoraChipAndReadOnlyRow: OK ($($loraTitle.Current.Name) [$($readOnlyBadge.Current.Name)])"

    # 3. Switch back to All models and toggle Fast (Lightning) on SDXL Base 1.0
    $allChip = Wait-For $win { param($r) Find-Named $r 'Show models of every kind' } 'All models filter chip'
    Toggle-El $allChip 'All models filter chip'
    Start-Sleep -Milliseconds 600

    $lightningBtn = Wait-For $win { param($r) Find-Named $r 'Fast (Lightning) preset for SDXL Base 1.0' } 'Fast (Lightning) toggle for SDXL Base 1.0'
    try {
        $sip = $lightningBtn.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern)
        if ($sip -ne $null) { $sip.ScrollIntoView(); Start-Sleep -Milliseconds 150 }
    } catch { }
    $tp = $lightningBtn.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $before = $tp.Current.ToggleState
    if ($before -ne [System.Windows.Automation.ToggleState]::Off) {
        throw "Expected Fast (Lightning) initial ToggleState Off, got $before"
    }
    $tp.Toggle()
    Start-Sleep -Milliseconds 300
    $after = $lightningBtn.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
    if ($after -ne [System.Windows.Automation.ToggleState]::On) {
        throw "Expected Fast (Lightning) ToggleState On after click, got $after"
    }
    $results += "FastLightningToggle: OK (before=$before, after=$after)"

    # 4. Also verify Wan 2.2 A14B (Q4) exposes Fast (Lightning) toggle
    $wanBtn = Wait-For $win { param($r) Find-Named $r 'Fast (Lightning) preset for Wan 2.2 A14B (Q4)' } 'Fast (Lightning) toggle for Wan 2.2 A14B (Q4)'
    $results += "Wan22LightningTogglePresent: OK ($($wanBtn.Current.Name))"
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
    $results += "LEFTOVER_PROCS=$(@($left).Count)"
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
    $results | ForEach-Object { Write-Output $_ }
}
