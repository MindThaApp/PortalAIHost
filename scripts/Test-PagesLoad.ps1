<#
Page-content check for a built app folder. Each page is started on its OWN hidden desktop
(CreateDesktop + STARTUPINFO.lpDesktop), so nothing appears on or takes focus from the user's desktop.
The app's window is read with UI Automation from a thread attached to that desktop; the element count
must reach the minimum and the navigation entries must exist. The app process is killed by its own pid and
the desktop is closed in finally. Own temp data root per page, no input is injected.
Usage: scripts\Test-PagesLoad.ps1 -Exe <path to PortalAIHost.App.exe> [-MinElements 35] [-DamagedSettings [-ExpectText 'text']]
-DamagedSettings starts with an app-state.json that has no crash-report choice (the unreadable-settings case) and reports where the notice text is shown.
Exit code 0 = every page has content, 1 = at least one page is empty or the app exited.
#>
param([Parameter(Mandatory)][string]$Exe, [int]$MinElements = 35, [switch]$DamagedSettings, [string]$ExpectText = "could not be read", [switch]$ShowNames)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -ReferencedAssemblies UIAutomationClient, UIAutomationTypes, WindowsBase -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
public static class HiddenDesktopRun
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr devmode, int flags, uint access, IntPtr sa);
    [DllImport("user32.dll", SetLastError = true)] static extern bool CloseDesktop(IntPtr h);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr h);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO { public int cb; public string lpReserved, lpDesktop, lpTitle; public int x, y, xs, ys, xc, yc, fill, flags; public short show, res2; public IntPtr res2p, hin, hout, herr; }
    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int pid, tid; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcess(string app, string cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, uint code);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    // Returns "elements|exitcode|names" style result: "ok:<count>:<names joined by \u0001>" or "exited:<code>" or "nowindow".
    public static string Run(string exe, string args, int waitSeconds)
    {
        string result = "nowindow";
        var name = "pgchk-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        IntPtr desk = CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000 /*GENERIC_ALL*/, IntPtr.Zero);
        if (desk == IntPtr.Zero) return "error:CreateDesktop " + Marshal.GetLastWin32Error();
        var pi = new PROCESS_INFORMATION();
        bool started = false;
        try
        {
            var si = new STARTUPINFO(); si.cb = Marshal.SizeOf(si); si.lpDesktop = name;
            if (!CreateProcess(null, "\"" + exe + "\" " + args, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, System.IO.Path.GetDirectoryName(exe), ref si, out pi))
                return "error:CreateProcess " + Marshal.GetLastWin32Error();
            started = true;
            var t = new Thread(() =>
            {
                try
                {
                    if (!SetThreadDesktop(desk)) { result = "error:SetThreadDesktop " + Marshal.GetLastWin32Error(); return; }
                    var end = DateTime.UtcNow.AddSeconds(waitSeconds);
                    while (DateTime.UtcNow < end)
                    {
                        Thread.Sleep(2000);
                        uint code;
                        if (WaitForSingleObject(pi.hProcess, 0) == 0) { GetExitCodeProcess(pi.hProcess, out code); result = "exited:" + code; return; }
                        var wins = AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, pi.pid));
                        if (wins.Count > 0)
                        {
                            Thread.Sleep(6000);
                            var all = wins[0].FindAll(TreeScope.Descendants, Condition.TrueCondition);
                            var names = new List<string>();
                            foreach (AutomationElement e in all) names.Add(e.Current.Name ?? "");
                            result = "ok:" + all.Count + ":" + string.Join("\u0001", names);
                            return;
                        }
                    }
                }
                catch (Exception ex) { result = "error:" + ex.Message; }
            });
            t.SetApartmentState(ApartmentState.MTA);
            t.Start(); t.Join();
            return result;
        }
        finally
        {
            if (started) { TerminateProcess(pi.hProcess, 1); WaitForSingleObject(pi.hProcess, 8000); CloseHandle(pi.hProcess); CloseHandle(pi.hThread); }
            CloseDesktop(desk);
        }
    }
}
'@
$required = 'Home', 'Models', 'Settings', 'About'   # navigation entries every working window shows
$bad = 0
$pages = if ($DamagedSettings) { @('settings/privacy', 'home') } else { @('home', 'models', 'apps', 'tryit', 'settings', 'about') }
foreach ($pg in $pages) {
    $root = Join-Path $env:TEMP ('pgchk-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory $root | Out-Null
    $state = if ($DamagedSettings) { '{"FirstRunDone":true,"Appearance":{"Theme":"Dark","Material":"Solid","Motion":"Off"}}' } else { '{"FirstRunDone":true,"Appearance":{"Theme":"Dark","Material":"Solid","Motion":"Off"}}' }
    $state | Set-Content (Join-Path $root 'app-state.json')
    try {
        $raw = [HiddenDesktopRun]::Run($Exe, "--no-activate --fake=loaded `"--data-root=$root`" `"--state-dir=$root`" --page=$pg", 40)
    } finally { Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue }
    if ($raw -like 'ok:*') {
        $parts = $raw.Split(':', 3); $count = [int]$parts[1]; $names = $parts[2].Split([char]1)
        if ($ShowNames) { ($names | Where-Object { $_ } | Select-Object -Unique) -join " | " }
        $missing = @($required | Where-Object { $names -notcontains $_ })
        if ($count -lt $MinElements) { $res = "FAIL only $count elements (min $MinElements)" }
        elseif ($missing.Count) { $res = "FAIL navigation missing: $($missing -join ', ')" }
        elseif ($DamagedSettings) {
            $hit = @($names | Where-Object { $_ -like "*$ExpectText*" })
            $res = if ($hit.Count) { "ok $count elements, notice shown" } else { "NOTE $count elements, notice text not on this page" }
        }
        else { $res = "ok $count elements" }
    } elseif ($raw -like 'exited:*') { $res = "FAIL exited with code $($raw.Substring(7))" }
    else { $res = "FAIL $raw" }
    if ($res -like 'FAIL*') { $bad++ }
    "{0,-9} {1}" -f $pg, $res
}
if ($bad) { "$bad page(s) failed"; exit 1 }
'all pages have content'
