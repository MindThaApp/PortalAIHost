# Verifies split-GGUF broken store.json detection and "Fix: group into one model" banner via UI Automation
# against the real host Service + App inside an isolated PORTALAIHOST_TEST_DATA_ROOT folder.
# Guards live UIA execution with Global\PortalMarathonUiSmokeLock when owner-away.flag is active.
param(
    [string]$AppBuildDir = (Join-Path (Split-Path -Parent $PSScriptRoot) 'bin\Release\net10.0-windows10.0.26100.0\win-x64'),
    [string]$ServiceBuildDir = '',
    [string]$OwnerAwayFlag = $env:PORTAL_OWNER_AWAY_FLAG,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($ServiceBuildDir)) {
    $ServiceBuildDir = Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'PortalAIHost.Service\bin\Release\net10.0-windows'
}

if (-not $Force -and ([string]::IsNullOrWhiteSpace($OwnerAwayFlag) -or -not (Test-Path -LiteralPath $OwnerAwayFlag))) {
    Write-Output "SKIPPED: owner-away flag not active ($OwnerAwayFlag)"
    exit 0
}

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$mutex = [System.Threading.Mutex]::new($false, 'Global\PortalMarathonUiSmokeLock')
$acquired = $false
$work = $null
$svcProc = $null
$appProc = $null
$appWin = $null
$prevTestRoot = $env:PORTALAIHOST_TEST_DATA_ROOT

try {
    try {
        $acquired = $mutex.WaitOne([TimeSpan]::FromMinutes(25))
    } catch [System.Threading.AbandonedMutexException] {
        $acquired = $true
    }
    if (-not $acquired) { throw 'Timed out waiting for Global\PortalMarathonUiSmokeLock.' }

    if (-not (Test-Path -LiteralPath $AppBuildDir)) { throw "App build folder missing: $AppBuildDir" }
    if (-not (Test-Path -LiteralPath $ServiceBuildDir)) { throw "Service build folder missing: $ServiceBuildDir" }

    $work = Join-Path $env:TEMP ('pah-uia-split-' + [guid]::NewGuid().ToString('N'))
    $appCopy = Join-Path $work 'app'
    $svcCopy = Join-Path $work 'service'
    $dataRoot = Join-Path $work 'data'
    $modelsDir = Join-Path $dataRoot 'models'
    $extDir = Join-Path $dataRoot 'external-splits'
    $stateDir = Join-Path $work 'state'
    New-Item -ItemType Directory -Path $appCopy, $svcCopy, $dataRoot, $modelsDir, $extDir, $stateDir | Out-Null

    Copy-Item -Path (Join-Path $AppBuildDir '*') -Destination $appCopy -Recurse
    Copy-Item -Path (Join-Path $ServiceBuildDir '*') -Destination $svcCopy -Recurse

    $appExe = Join-Path $appCopy 'PortalAIHost.App.exe'
    $svcExe = Join-Path $svcCopy 'PortalAIHost.Service.exe'
    if (-not (Test-Path -LiteralPath $appExe)) { throw "App executable missing: $appExe" }
    if (-not (Test-Path -LiteralPath $svcExe)) { throw "Service executable missing: $svcExe" }

    # Mark isolated test data root and create store marker.
    Set-Content -Path (Join-Path $dataRoot '.portal-ai-host-test-root') -Value 'test-root' -Encoding UTF8
    $storeId = [guid]::NewGuid()
    $markerObj = @{
        kind = 'portal-ai-host-store'
        store_id = $storeId.ToString()
        created = [DateTimeOffset]::UtcNow.ToString('O')
    } | ConvertTo-Json -Depth 4
    [System.IO.File]::WriteAllText((Join-Path $modelsDir '.portal-ai-host-store'), $markerObj, [System.Text.UTF8Encoding]::new($false))

    # Write fake 3-part split GGUF set (part 1 holds valid minimal GGUF v3 header with Split UIA Model name).
    function New-MinimalGgufBytes([string]$modelName, [int]$fillerBytes = 2048) {
        $ms = [System.IO.MemoryStream]::new()
        $bw = [System.IO.BinaryWriter]::new($ms, [System.Text.Encoding]::UTF8)
        $bw.Write([System.Text.Encoding]::ASCII.GetBytes('GGUF'))
        $bw.Write([uint32]3)
        $bw.Write([uint64]1)
        $bw.Write([uint64]2)
        function Write-Str([System.IO.BinaryWriter]$w, [string]$s) {
            $bytes = [System.Text.Encoding]::UTF8.GetBytes($s)
            $w.Write([uint64]$bytes.Length)
            $w.Write($bytes)
        }
        Write-Str $bw 'general.architecture'; $bw.Write([uint32]8); Write-Str $bw 'llama'
        Write-Str $bw 'general.name'; $bw.Write([uint32]8); Write-Str $bw $modelName
        $bw.Write((New-Object byte[] $fillerBytes))
        $bw.Flush()
        return $ms.ToArray()
    }

    $p1 = Join-Path $extDir 'SplitUiaDemo-00001-of-00003.gguf'
    $p2 = Join-Path $extDir 'SplitUiaDemo-00002-of-00003.gguf'
    $p3 = Join-Path $extDir 'SplitUiaDemo-00003-of-00003.gguf'
    $b1 = New-MinimalGgufBytes -modelName 'Split UIA Model' -fillerBytes 2048
    $b2 = New-Object byte[] 3072
    $b3 = New-Object byte[] 4096
    [System.IO.File]::WriteAllBytes($p1, $b1)
    [System.IO.File]::WriteAllBytes($p2, $b2)
    [System.IO.File]::WriteAllBytes($p3, $b3)

    # Seed broken store.json where 00002 and 00003 are separate orphan records and 00001 sits alongside on disk.
    $brokenStore = @{
        version = 1
        store_id = $storeId.ToString()
        models = @(
            @{
                id = 'external-split-uia-2'
                display_name = 'SplitUiaDemo-00002-of-00003'
                kind = 'chat'
                engine = 'llama-server'
                origin = 'External'
                source_app = 'lmstudio'
                files = @(
                    @{ name = 'SplitUiaDemo-00002-of-00003.gguf'; path = $p2; size = [long]$b2.Length; state = 'Verified' }
                )
            },
            @{
                id = 'external-split-uia-3'
                display_name = 'SplitUiaDemo-00003-of-00003'
                kind = 'chat'
                engine = 'llama-server'
                origin = 'External'
                source_app = 'lmstudio'
                files = @(
                    @{ name = 'SplitUiaDemo-00003-of-00003.gguf'; path = $p3; size = [long]$b3.Length; state = 'Verified' }
                )
            }
        )
    } | ConvertTo-Json -Depth 6
    [System.IO.File]::WriteAllText((Join-Path $modelsDir 'store.json'), $brokenStore, [System.Text.UTF8Encoding]::new($false))

    # Helpers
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

    function Find-Named($win, [string]$name) {
        $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
        return $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    }

    function Wait-Named($win, [string]$name, [int]$timeoutSec = 15) {
        $deadline = (Get-Date).AddSeconds($timeoutSec)
        while ((Get-Date) -lt $deadline) {
            $el = Find-Named $win $name
            if ($el -ne $null) { return $el }
            Start-Sleep -Milliseconds 250
        }
        return $null
    }

    function Wait-Gone($win, [string]$name, [int]$timeoutSec = 15) {
        $deadline = (Get-Date).AddSeconds($timeoutSec)
        while ((Get-Date) -lt $deadline) {
            $el = Find-Named $win $name
            if ($el -eq $null -or $el.Current.IsOffscreen) { return $true }
            Start-Sleep -Milliseconds 250
        }
        return $false
    }

    function Invoke-Element($el, [string]$label) {
        if ($el -eq $null) { throw "UI element not found: $label" }
        $inv = $null
        if ($el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$inv)) {
            $inv.Invoke()
            return
        }
        throw "Element '$label' does not support InvokePattern"
    }

    $env:PORTALAIHOST_TEST_DATA_ROOT = $dataRoot
    $svcProc = Start-Process -FilePath $svcExe -PassThru -WorkingDirectory $svcCopy
    Start-Sleep -Seconds 3
    if ($svcProc.HasExited) { throw "Service exited early with code $($svcProc.ExitCode)" }

    $appArgs = @('--offscreen', '--skip-first-run', '--page=models', ('--state-dir=' + $stateDir))
    $appProc = Start-Process -FilePath $appExe -ArgumentList $appArgs -PassThru -WorkingDirectory $appCopy
    $appWin = Get-AppWindow $appProc.Id 25

    $fixBtn = Wait-Named $appWin 'Fix: group into one model' 20
    if ($fixBtn -eq $null) {
        $names = @($appWin.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Unique)
        throw "Orphan split Fix button not found. Visible names: $($names -join ' | ')"
    }
    Write-Output 'PASS 1: Orphan split banner and "Fix: group into one model" button visible'

    Invoke-Element $fixBtn 'Fix: group into one model'
    if (-not (Wait-Gone $appWin 'Fix: group into one model' 15)) {
        throw 'Fix button remained visible after invoking migration'
    }

    $groupedModelEl = Wait-Named $appWin 'Split UIA Model' 15
    if ($groupedModelEl -eq $null) {
        throw 'Grouped model "Split UIA Model" not found after migration'
    }
    Write-Output 'PASS 2: Grouped model "Split UIA Model" visible and orphan banner dismissed'

    # Verify store.json and 100% shard preservation on disk
    $updatedJson = Get-Content -LiteralPath (Join-Path $modelsDir 'store.json') -Raw | ConvertFrom-Json
    if ($updatedJson.models.Count -ne 1) {
        throw "Expected exactly 1 grouped model in store.json, got $($updatedJson.models.Count)"
    }
    $m = $updatedJson.models[0]
    if ($m.files.Count -ne 3) {
        $fileDesc = ($m.files | ForEach-Object { "$($_.name) ($($_.path))" }) -join '; '
        throw "Expected 3 shards in grouped model record, got $($m.files.Count): $fileDesc"
    }
    if ($m.files[0].name -ne 'SplitUiaDemo-00001-of-00003.gguf') {
        throw "Expected shard 1 first, got $($m.files[0].name)"
    }
    foreach ($shardPath in @($p1, $p2, $p3)) {
        if (-not (Test-Path -LiteralPath $shardPath)) {
            throw "Shard deleted on disk unexpectedly: $shardPath"
        }
    }
    Write-Output 'PASS 3: store.json merged into 1 model (3 shards ordered 00001..00003) and 100% of disk files preserved'
} finally {
    $env:PORTALAIHOST_TEST_DATA_ROOT = $prevTestRoot
    if ($appWin -ne $null) {
        try { $appWin.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() } catch { }
    }
    if ($appProc -ne $null -and -not $appProc.HasExited) {
        if (-not $appProc.WaitForExit(5000)) {
            Stop-Process -Id $appProc.Id -Force -ErrorAction SilentlyContinue
            $appProc.WaitForExit(3000) | Out-Null
        }
    }
    if ($svcProc -ne $null -and -not $svcProc.HasExited) {
        Stop-Process -Id $svcProc.Id -Force -ErrorAction SilentlyContinue
        $svcProc.WaitForExit(3000) | Out-Null
    }
    if ($work) {
        $leftApp = @(Get-CimInstance Win32_Process -Filter "Name='PortalAIHost.App.exe'" -ErrorAction SilentlyContinue | Where-Object { $_.ExecutablePath -like "$work*" }).Count
        $leftSvc = @(Get-CimInstance Win32_Process -Filter "Name='PortalAIHost.Service.exe'" -ErrorAction SilentlyContinue | Where-Object { $_.ExecutablePath -like "$work*" }).Count
        Write-Output "INSTANCES_LEFT=$($leftApp + $leftSvc)"
        if ($work.StartsWith($env:TEMP, [StringComparison]::OrdinalIgnoreCase) -and (Test-Path -LiteralPath $work)) {
            Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
    if ($acquired) {
        try { $mutex.ReleaseMutex() } catch { }
    }
    $mutex.Dispose()
}
