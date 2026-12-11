using System.Runtime.InteropServices;
using System.Text;
using Portal.AiHost.Platform.Windows.Tray;

namespace Portal.AiHost.Platform.Windows.Tests.Tray;

public sealed class TrayMenuTests
{
    [DllImport("user32.dll")]
    private static extern int GetMenuItemCount(nint hMenu);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetMenuStringW(nint hMenu, uint uIDItem, StringBuilder lpString, int cchMax, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetMenuItemID(nint hMenu, int nPos);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(nint hMenu);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SendMessageW(nint hwnd, uint msg, nint wParam, nint lParam);

    private const uint MfByPosition = 0x400;

    private static List<(uint Id, string Text)> ReadMenuItems(nint menu)
    {
        var count = GetMenuItemCount(menu);
        var items = new List<(uint, string)>(count);
        for (var i = 0; i < count; i++)
        {
            var id = GetMenuItemID(menu, i);
            var sb = new StringBuilder(256);
            _ = GetMenuStringW(menu, (uint)i, sb, sb.Capacity, MfByPosition);
            items.Add((id, sb.ToString()));
        }

        return items;
    }

    [Fact]
    public void Tray_menu_includes_open_stop_host_and_exit_with_extra_rows_and_dynamic_labels()
    {
        using var tray = TrayIcon.Start(showIcon: false);
        tray.ExtraMenu = () => [new TrayMenuEntry("Load model", () => { })];

        var (menu1, extra1) = tray.BuildPopupMenu();
        try
        {
            Assert.Single(extra1);
            var items = ReadMenuItems(menu1);
            Assert.Equal(5, items.Count);
            Assert.Equal("Open", items[0].Text);
            Assert.Equal("Load model", items[1].Text);
            Assert.Equal("", items[2].Text); // separator
            Assert.Equal("Stop host (keep window open)", items[3].Text);
            Assert.Equal("Exit", items[4].Text);
        }
        finally
        {
            DestroyMenu(menu1);
        }

        tray.SetLabels("Öffnen", "Host beenden (Fenster geöffnet lassen)", "Beenden");
        var (menu2, _) = tray.BuildPopupMenu();
        try
        {
            var items = ReadMenuItems(menu2);
            Assert.Equal("Öffnen", items[0].Text);
            Assert.Equal("Host beenden (Fenster geöffnet lassen)", items[3].Text);
            Assert.Equal("Beenden", items[4].Text);
        }
        finally
        {
            DestroyMenu(menu2);
        }
    }

    [Fact]
    public void Tray_menu_commands_raise_open_stop_host_and_quit_events()
    {
        using var tray = TrayIcon.Start(showIcon: false, allowTestInvoke: true);
        var opened = 0;
        var stopped = 0;
        var quit = 0;
        tray.OpenRequested += (_, _) => opened++;
        tray.StopHostRequested += (_, _) => stopped++;
        tray.QuitRequested += (_, _) => quit++;

        _ = SendMessageW(tray.WindowHandle, TrayIcon.WmInvokeTrayCommand, TrayIcon.CmdOpen, 0);
        _ = SendMessageW(tray.WindowHandle, TrayIcon.WmInvokeTrayCommand, TrayIcon.CmdStopHost, 0);
        _ = SendMessageW(tray.WindowHandle, TrayIcon.WmInvokeTrayCommand, TrayIcon.CmdQuit, 0);

        Assert.Equal(1, opened);
        Assert.Equal(1, stopped);
        Assert.Equal(1, quit);
    }

    [Fact]
    public void Test_invoke_message_is_ignored_when_not_enabled()
    {
        using var tray = TrayIcon.Start(showIcon: false, allowTestInvoke: false);
        var quit = 0;
        tray.QuitRequested += (_, _) => quit++;

        _ = SendMessageW(tray.WindowHandle, TrayIcon.WmInvokeTrayCommand, TrayIcon.CmdQuit, 0);

        Assert.Equal(0, quit);
    }
}
