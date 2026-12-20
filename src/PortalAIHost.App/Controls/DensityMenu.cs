using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.Controls;

/// <summary>
/// Shared right-click context menu and App-menu submenu for switching button &amp; toolbar density
/// across Dense, Compact, Comfortable, and Spacious without opening Settings.
/// </summary>
internal static class DensityMenu
{
    private static readonly (DensityChoice Choice, string Key)[] Choices =
    [
        (DensityChoice.Dense, "Vm_Density_Dense"),
        (DensityChoice.Compact, "Vm_DensityMenu_Compact"),
        (DensityChoice.Comfortable, "Vm_Density_Comfortable"),
        (DensityChoice.Spacious, "Vm_Density_Spacious"),
    ];

    /// <summary>Creates a right-click <see cref="MenuFlyout"/> with the 4 density radio options.</summary>
    public static MenuFlyout Create(IStrings strings)
    {
        var menu = new MenuFlyout();
        var headerText = strings.Get("Vm_DensityMenu_Header");
        var header = new MenuFlyoutItem { Text = headerText, IsEnabled = false };
        AutomationProperties.SetName(header, headerText);
        menu.Items.Add(header);
        menu.Items.Add(new MenuFlyoutSeparator());

        var radios = AddRadioItems(menu.Items, strings);
        menu.Opening += (_, _) => SyncChecked(radios);
        return menu;
    }

    /// <summary>Populates a keyboard-accessible <see cref="MenuFlyoutSubItem"/> inside the App menu.</summary>
    public static void WireSubMenu(MenuFlyout? parentFlyout, MenuFlyoutSubItem subItem, IStrings strings)
    {
        subItem.Items.Clear();
        var radios = AddRadioItems(subItem.Items, strings);
        SyncChecked(radios);
        if (parentFlyout is not null)
        {
            parentFlyout.Opening += (_, _) => SyncChecked(radios);
        }
    }

    /// <summary>Attaches a density right-click context menu to the given element.</summary>
    public static void Attach(FrameworkElement element, IStrings strings) =>
        element.ContextFlyout = Create(strings);

    private static List<(DensityChoice Choice, RadioMenuFlyoutItem Item)> AddRadioItems(IList<MenuFlyoutItemBase> target, IStrings strings)
    {
        var radios = new List<(DensityChoice Choice, RadioMenuFlyoutItem Item)>(Choices.Length);
        foreach (var (choice, key) in Choices)
        {
            var label = strings.Get(key);
            var item = new RadioMenuFlyoutItem
            {
                Text = label,
                GroupName = "ButtonDensity",
                IsChecked = DensityPreference.Current == choice,
            };
            AutomationProperties.SetName(item, label);
            AutomationProperties.SetHelpText(item, strings.Get("Vm_DensityMenu_ItemHelp"));
            AutomationProperties.SetAutomationId(item, "DensityMenu_" + choice);
            var captured = choice;
            item.Click += (_, _) => DensityPreference.RequestChange(captured);
            target.Add(item);
            radios.Add((choice, item));
        }

        return radios;
    }

    private static void SyncChecked(List<(DensityChoice Choice, RadioMenuFlyoutItem Item)> radios)
    {
        var current = DensityPreference.Current;
        foreach (var (choice, item) in radios)
        {
            item.IsChecked = choice == current;
        }
    }
}
