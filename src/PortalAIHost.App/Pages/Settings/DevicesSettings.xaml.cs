using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Portal.AiHost.Core.Remote;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Pages.Settings;

/// <summary>Other devices: let other devices use this PC, pair a device, relay and the device list.</summary>
public sealed partial class DevicesSettings : UserControl, ISettingsTopic
{
    public DevicesSettings(SettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        viewModel.PropertyChanged += OnViewModelChanged;
        Unloaded += (_, _) => viewModel.PropertyChanged -= OnViewModelChanged;
        ShowSeverity();
        ShowStateSeverity();
        ShowQr();
    }

    public SettingsViewModel ViewModel { get; }

    public void ShowAnchor(string? anchor) => SettingsAnchors.Show(this, anchor);

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.MessageKind)) ShowSeverity();
        if (e.PropertyName is nameof(SettingsViewModel.IsDevicesStateStatusError) or nameof(SettingsViewModel.IsDevicesStateStatusWarning)) ShowStateSeverity();
        if (e.PropertyName == nameof(SettingsViewModel.PairingQrText)) ShowQr();
    }

    private void ShowStateSeverity() => DevicesStateStatusBar.Severity =
        ViewModel.IsDevicesStateStatusError ? InfoBarSeverity.Error
        : ViewModel.IsDevicesStateStatusWarning ? InfoBarSeverity.Warning
        : InfoBarSeverity.Informational;

    private void ShowSeverity() => RemoteResultBar.Severity = ViewModel.MessageKind switch
    {
        SettingsViewModel.MessageSuccess => InfoBarSeverity.Success,
        SettingsViewModel.MessageWarning => InfoBarSeverity.Warning,
        SettingsViewModel.MessageError => InfoBarSeverity.Error,
        _ => InfoBarSeverity.Informational,
    };

    /// <summary>Copies the pairing link (the text of the QR code). Never throws: a busy clipboard is retried, then ignored.</summary>
    private void OnCopyPairingLink(object sender, RoutedEventArgs e)
    {
        var text = ViewModel.PairingLinkText;
        if (text.Length == 0) return;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
                package.SetText(text);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
                return;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                System.Threading.Thread.Sleep(50);
            }
        }
    }

    private void OnModelControlToggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch { Tag: string id } toggle) _ = ViewModel.SetModelControlAsync(id, toggle.IsOn);
    }

    private void OnUseExternalModelsToggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch { Tag: string id } toggle) _ = ViewModel.SetUseExternalModelsAsync(id, toggle.IsOn);
    }

    private void OnTakeBack(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string kind }) ViewModel.TakeBackCommand.Execute(kind);
    }

    private void OnRemoveDevice(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id }) ViewModel.RemoveDeviceCommand.Execute(id);
    }

    /// <summary>Draws the pairing QR code: black modules on white with the 4-module quiet zone, 6 pixels per module.</summary>
    private void ShowQr()
    {
        var text = ViewModel.PairingQrText;
        if (text.Length == 0)
        {
            PairingQr.Source = null;
            return;
        }

        try
        {
            var qr = QrCode.Encode(text);
            const int scale = 6, quiet = 4;
            var side = (qr.Size + 2 * quiet) * scale;
            var pixels = new byte[side * side * 4];
            Array.Fill(pixels, (byte)0xFF);
            for (var y = 0; y < qr.Size; y++)
            {
                for (var x = 0; x < qr.Size; x++)
                {
                    if (!qr[x, y]) continue;
                    for (var dy = 0; dy < scale; dy++)
                    {
                        for (var dx = 0; dx < scale; dx++)
                        {
                            var i = (((y + quiet) * scale + dy) * side + (x + quiet) * scale + dx) * 4;
                            pixels[i] = pixels[i + 1] = pixels[i + 2] = 0; // blue, green, red; alpha stays opaque
                        }
                    }
                }
            }

            var bitmap = new Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap(side, side);
            using (var stream = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsStream(bitmap.PixelBuffer))
            {
                stream.Write(pixels, 0, pixels.Length);
            }

            bitmap.Invalidate();
            PairingQr.Source = bitmap;
        }
        catch (ArgumentException)
        {
            PairingQr.Source = null; // too long for the code: the digits above still work
        }
    }
}
