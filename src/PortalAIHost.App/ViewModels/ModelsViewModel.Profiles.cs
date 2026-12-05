using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One capability row in the Task-aware profiles strip on ModelsPage (Fast / Balanced / Best).</summary>
public sealed partial class ModelProfileRowViewModel : ObservableObject
{
    private readonly IStrings _s;
    private readonly Action<ModelProfileRowViewModel, ModelProfileTier> _onSelected;

    public ModelProfileRowViewModel(
        ModelProfiles.CapabilitySpec spec,
        ModelProfileTier initialTier,
        IStrings strings,
        Action<ModelProfileRowViewModel, ModelProfileTier> onSelected)
    {
        _s = strings;
        _onSelected = onSelected;
        CapabilityId = spec.Id;
        Glyph = spec.Glyph;
        Label = strings.Get(spec.LabelKey);
        Tooltip = strings.Get(spec.TooltipKey);
        _tier = initialTier;
        FastName = strings.Format("Vm_ProfileChoose", Label, strings.Get("Vm_ProfileFast"));
        BalancedName = strings.Format("Vm_ProfileChoose", Label, strings.Get("Vm_ProfileBalanced"));
        BestName = strings.Format("Vm_ProfileChoose", Label, strings.Get("Vm_ProfileBest"));
        UpdateSelectionFlags();
    }

    public string CapabilityId { get; }
    public string Glyph { get; }
    public string Label { get; }
    public string Tooltip { get; }
    public string FastName { get; }
    public string BalancedName { get; }
    public string BestName { get; }

    [ObservableProperty] private ModelProfileTier _tier;
    [ObservableProperty] private bool _isFast;
    [ObservableProperty] private bool _isBalanced;
    [ObservableProperty] private bool _isBest;
    [ObservableProperty] private string _targetModelText = "";
    [ObservableProperty] private string? _targetModelId;

    public void UpdateTarget(IReadOnlyList<CatalogueModelSummary> models)
    {
        var picked = ModelProfiles.PickModel(CapabilityId, Tier, models);
        TargetModelId = picked?.Id;
        TargetModelText = picked is not null
            ? picked.DisplayName
            : _s.Get("Vm_ProfileNoInstalled");
    }

    public void ApplyExternalTier(ModelProfileTier tier, IReadOnlyList<CatalogueModelSummary> models)
    {
        Tier = tier;
        UpdateSelectionFlags();
        UpdateTarget(models);
    }

    [RelayCommand]
    private void SelectFast() => Choose(ModelProfileTier.Fast);

    [RelayCommand]
    private void SelectBalanced() => Choose(ModelProfileTier.Balanced);

    [RelayCommand]
    private void SelectBest() => Choose(ModelProfileTier.Best);

    public void Choose(ModelProfileTier next)
    {
        if (Tier == next)
        {
            UpdateSelectionFlags();
            return;
        }

        Tier = next;
        UpdateSelectionFlags();
        _onSelected(this, next);
    }

    private void UpdateSelectionFlags()
    {
        IsFast = Tier == ModelProfileTier.Fast;
        IsBalanced = Tier == ModelProfileTier.Balanced;
        IsBest = Tier == ModelProfileTier.Best;
    }
}

public sealed partial class ModelsViewModel
{
    private IReadOnlyList<CatalogueModelSummary> _lastSummaryModels = [];

    /// <summary>Fast / Balanced / Best profile rows per capability (Chat, Coding, Vision, Embeddings).</summary>
    public ObservableCollection<ModelProfileRowViewModel> ProfileRows { get; } = new();

    [ObservableProperty] private string _profileSummaryLine = "";

    private void InitProfiles()
    {
        ProfileRows.Clear();
        foreach (var cap in ModelProfiles.Capabilities)
        {
            var tier = ModelProfiles.GetTier(_shell.State.ModelProfiles, cap.Id);
            ProfileRows.Add(new ModelProfileRowViewModel(cap, tier, _s, OnProfileSelected));
        }

        UpdateProfilesSummary();
        _shell.State.ModelProfilesChanged += OnExternalProfilesChanged;
    }

    private void DisposeProfiles() => _shell.State.ModelProfilesChanged -= OnExternalProfilesChanged;

    private void RefreshProfiles(IReadOnlyList<CatalogueModelSummary> models)
    {
        _lastSummaryModels = models;
        foreach (var row in ProfileRows)
        {
            var tier = ModelProfiles.GetTier(_shell.State.ModelProfiles, row.CapabilityId);
            row.ApplyExternalTier(tier, models);
        }

        UpdateProfilesSummary();
    }

    private void OnExternalProfilesChanged() => _ui.Post(() => RefreshProfiles(_lastSummaryModels));

    private void OnProfileSelected(ModelProfileRowViewModel row, ModelProfileTier tier)
    {
        _shell.State.SaveModelProfile(row.CapabilityId, tier);
        row.UpdateTarget(_lastSummaryModels);
        UpdateProfilesSummary();
    }

    private void UpdateProfilesSummary()
    {
        var chatTier = ModelProfiles.GetTier(_shell.State.ModelProfiles, ModelProfiles.Chat);
        var tierLabel = _s.Get(ModelProfiles.TierLabelKey(chatTier));
        var chatRow = ProfileRows.FirstOrDefault(r => r.CapabilityId == ModelProfiles.Chat);
        ProfileSummaryLine = chatRow is { TargetModelId: not null }
            ? _s.Format("Vm_ProfileSummaryWithModel", tierLabel, chatRow.TargetModelText)
            : _s.Format("Vm_ProfileSummaryTierOnly", tierLabel);
    }
}
