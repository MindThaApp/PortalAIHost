using CommunityToolkit.Mvvm.ComponentModel;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One row of Settings > Engine downloads: name, size, a state chip, and progress while it downloads.</summary>
public sealed partial class EngineRowViewModel : ObservableObject
{
    private readonly IStrings _s;

    public EngineRowViewModel(EngineFlavourInfo info, IStrings strings)
    {
        _s = strings;
        Id = info.Id;
        Engine = info.Engine;
        Size = info.Size;
        Requires = info.Requires;
        Apply(info.State, null, 0, 0);
    }

    public string Id { get; }
    public string Engine { get; }
    public long Size { get; }
    public IReadOnlyList<string> Requires { get; }

    public string Title => _s.Get(Engine switch
    {
        "llama" => "Vm_Engine_Llama",
        "sdcpp" => "Vm_Engine_Sdcpp",
        "cudart" => "Vm_Engine_Cudart",
        "upscale" => "Vm_Engine_Upscale",
        _ => "Vm_Engine_Other",
    });

    /// <summary>Technical name and download size, small print under the title.</summary>
    public string Detail => Id + " · " + Fmt.Bytes(Size);

    [ObservableProperty] private string _state = EngineFlavourStates.Available;
    [ObservableProperty] private string _stateText = "";
    [ObservableProperty] private string _stateGlyph = "";
    [ObservableProperty] private string _tooltip = "";
    [ObservableProperty] private bool _canDownload;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isIndeterminate = true;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _isInstalled;
    [ObservableProperty] private bool _isBlocked;

    /// <summary>Shows a state from the list or from a progress event.</summary>
    public void Apply(string state, string? step, long done, long total)
    {
        State = state;
        IsBusy = state == EngineFlavourStates.Downloading;
        IsInstalled = state == EngineFlavourStates.Installed;
        IsBlocked = state == EngineFlavourStates.Blocked;
        CanDownload = state is EngineFlavourStates.Available or EngineFlavourStates.Failed;
        IsIndeterminate = IsBusy && (total <= 0 || step is not "downloading");
        Progress = total > 0 ? Math.Clamp(100.0 * done / total, 0, 100) : 0;
        Tooltip = _s.Format("Vm_Engine_DownloadTip", Title);
        (StateText, StateGlyph) = state switch
        {
            EngineFlavourStates.Installed => (_s.Get("Vm_Engine_Installed"), ""),
            EngineFlavourStates.Blocked => (_s.Get("Vm_Engine_Blocked"), ""),
            EngineFlavourStates.Unavailable => (_s.Get("Vm_Engine_Unavailable"), ""),
            EngineFlavourStates.Failed => (_s.Get("Vm_Engine_Failed"), ""),
            EngineFlavourStates.Downloading => (StepText(step, done, total), ""),
            _ => (_s.Get("Vm_Engine_Available"), ""),
        };
        if (IsBlocked) Tooltip = _s.Get("Vm_Engine_BlockedTip");
        else if (state == EngineFlavourStates.Unavailable) Tooltip = _s.Get("Vm_Engine_UnavailableTip");
    }

    private string StepText(string? step, long done, long total) => step switch
    {
        "verifying" => _s.Get("Vm_Engine_Verifying"),
        "extracting" => _s.Get("Vm_Engine_Extracting"),
        "downloading" when total > 0 => _s.Format("Vm_Engine_Downloading", Fmt.Bytes(done), Fmt.Bytes(total)),
        _ => _s.Get("Vm_Engine_Checking"),
    };
}
