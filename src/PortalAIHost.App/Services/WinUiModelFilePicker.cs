using Windows.Storage.Pickers;

namespace PortalAIHost.App.Services;

/// <summary>The Windows file picker for "Add your own model", opened on the main window. Picking reads nothing.</summary>
public sealed class WinUiModelFilePicker : IModelFilePicker
{
    /// <summary>Set by the main window once it exists; a picker needs the window handle in a desktop app.</summary>
    public IntPtr WindowHandle { get; set; }

    public async Task<string?> PickModelFileAsync()
    {
        var files = await PickModelFilesAsync();
        return files.Count > 0 ? files[0] : null;
    }

    public async Task<IReadOnlyList<string>> PickModelFilesAsync()
    {
        if (WindowHandle == IntPtr.Zero) return [];
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads, ViewMode = PickerViewMode.List };
        picker.FileTypeFilter.Add(".gguf");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHandle);
        var files = await picker.PickMultipleFilesAsync();
        if (files is null || files.Count == 0) return [];
        var result = new List<string>(files.Count);
        foreach (var file in files)
        {
            if (!string.IsNullOrWhiteSpace(file?.Path))
            {
                result.Add(file.Path);
            }
        }
        return result;
    }

    public async Task<string?> PickFolderAsync()
    {
        if (WindowHandle == IntPtr.Zero) return null;
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder, ViewMode = PickerViewMode.List };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHandle);
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }
}
