# Window checks run only in the test account, outside the console session. No file, variable or switch can override it.
# Same rule as tests/PortalAIHost.Flyout.Tests/WindowTestSessionGuard.cs. Dot-source it, then call Assert-WindowTestSession.
Add-Type -Namespace PortalAIHost.Tools -Name WindowTestSession -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("kernel32.dll")]
public static extern uint WTSGetActiveConsoleSessionId();
'@

function Get-WindowTestSkipReason([int]$SessionId, [uint32]$ConsoleSessionId, [string]$UserName) {
    $account = ($UserName -split '\\')[-1].Trim()
    if ($SessionId -eq $ConsoleSessionId -or $account -ne 'SpTest') { return 'opens windows: run in the isolated test session' }
    return $null
}

function Assert-WindowTestSession {
    $session = [System.Diagnostics.Process]::GetCurrentProcess().SessionId
    $console = [PortalAIHost.Tools.WindowTestSession]::WTSGetActiveConsoleSessionId()
    $user = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
    $reason = Get-WindowTestSkipReason $session $console $user
    if ($reason) { throw "REFUSED: $reason" }
}
