using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Settings;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// Capability-gated <c>llama-server</c> engine feature toggles on Settings &gt; Speed and memory.
/// Every toggle is gated by the capabilities probed from the bundled binary (<c>llama-server --help</c>).
/// </summary>
public sealed partial class SettingsViewModel
{
    private bool _llamaLoading;
    private bool _llamaLoaded;
    private readonly HashSet<LlamaField> _llamaDirty = [];
    private LlamaFeatureSettings _savedLlama = new();
    private readonly List<string> _draftModelIds = [""];
    private int _missingDraftIndex = -1;

    private enum LlamaField
    {
        VisionProjector,
        ToolCallingAndGrammar,
        EmbeddingsAndRerank,
        RouterMode,
        SpeculativeDecoding,
        DraftModelId,
    }

    public ObservableCollection<string> DraftModelChoices { get; } = [];

    [ObservableProperty] private bool _llamaVisionEnabled = true;
    [ObservableProperty] private bool _llamaVisionSupported = true;
    [ObservableProperty] private bool _llamaToolsGrammarEnabled = true;
    [ObservableProperty] private bool _llamaToolsGrammarSupported = true;
    [ObservableProperty] private bool _llamaEmbeddingsRerankEnabled = true;
    [ObservableProperty] private bool _llamaEmbeddingsRerankSupported = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDraftModelPicker))]
    private bool _llamaRouterModeEnabled;
    [ObservableProperty] private bool _llamaRouterModeSupported = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDraftModelPicker))]
    private bool _llamaSpeculativeEnabled;
    [ObservableProperty] private bool _llamaSpeculativeSupported = true;

    [ObservableProperty] private int _draftModelIndex;
    [ObservableProperty] private string _llamaFeaturesUnsupportedNote = "";
    [ObservableProperty] private bool _hasLlamaFeaturesUnsupportedNote;
    [ObservableProperty] private string _llamaDraftMissingNote = "";
    [ObservableProperty] private bool _hasLlamaDraftMissingNote;

    public bool ShowDraftModelPicker => LlamaSpeculativeEnabled && DraftModelChoices.Count > 0;

    private void InitLlamaFeatures()
    {
        DraftModelChoices.Clear();
        DraftModelChoices.Add(_s.Get("Vm_LlamaDraft_Auto"));
        DraftModelIndex = 0;
    }

    private void ApplyLlamaFeatures(
        HostSettings settings,
        LlamaEngineFeatureCapabilities? caps,
        IReadOnlyList<CatalogueModelSummary>? catalogModels)
    {
        _llamaLoading = true;
        var llama = settings.Llama ?? new LlamaFeatureSettings();

        var probed = caps is { Probed: true };
        LlamaVisionSupported = !probed || caps!.VisionMmproj;
        LlamaToolsGrammarSupported = !probed || caps!.ToolCallingAndGrammar;
        LlamaEmbeddingsRerankSupported = !probed || caps!.EmbeddingsAndRerank || caps.Embeddings || caps.Rerank;
        LlamaRouterModeSupported = !probed || caps!.RouterMode;
        LlamaSpeculativeSupported = !probed || caps!.SpeculativeDecoding;

        LlamaVisionEnabled = llama.VisionProjector;
        LlamaToolsGrammarEnabled = llama.ToolCallingAndGrammar;
        LlamaEmbeddingsRerankEnabled = llama.EmbeddingsAndRerank;
        LlamaRouterModeEnabled = llama.RouterMode;
        LlamaSpeculativeEnabled = llama.SpeculativeDecoding;

        _draftModelIds.Clear();
        _draftModelIds.Add("");
        DraftModelChoices.Clear();
        DraftModelChoices.Add(_s.Get("Vm_LlamaDraft_Auto"));

        if (catalogModels is not null)
        {
            foreach (var m in catalogModels
                .Where(m => m.Installed && m.Kind == ModelKinds.Chat && !m.Damaged)
                .OrderBy(m => m.SizeBytes))
            {
                _draftModelIds.Add(m.Id);
                DraftModelChoices.Add(m.DisplayName);
            }
        }

        var draftResolution = SettingsSelectionPolicy.ResolveCustomStringChoice(
            llama.DraftModelId,
            _draftModelIds,
            StringComparison.Ordinal);
        if (draftResolution.AddedCustom && llama.DraftModelId is not null)
        {
            DraftModelChoices.Add(_s.Format("Vm_LlamaDraft_Missing", llama.DraftModelId));
            _missingDraftIndex = draftResolution.SelectedIndex;
            LlamaDraftMissingNote = _s.Format("Vm_LlamaDraftMissingNote", llama.DraftModelId);
            HasLlamaDraftMissingNote = true;
        }
        else
        {
            _missingDraftIndex = -1;
            LlamaDraftMissingNote = "";
            HasLlamaDraftMissingNote = false;
        }

        DraftModelIndex = draftResolution.SelectedIndex;

        var anyUnsupported = !LlamaVisionSupported
            || !LlamaToolsGrammarSupported
            || !LlamaEmbeddingsRerankSupported
            || !LlamaRouterModeSupported
            || !LlamaSpeculativeSupported;
        LlamaFeaturesUnsupportedNote = anyUnsupported ? _s.Get("Vm_LlamaFeaturesUnsupported") : "";
        HasLlamaFeaturesUnsupportedNote = anyUnsupported;

        OnPropertyChanged(nameof(ShowDraftModelPicker));
        _savedLlama = CloneLlama(llama);
        _llamaDirty.Clear();
        _llamaLoaded = true;
        _llamaLoading = false;
    }

    private bool IsLlamaReady => _settingsLoaded && _llamaLoaded && !_llamaLoading && !_loading;

    partial void OnLlamaVisionEnabledChanged(bool value)
    {
        var decision = SettingsSelectionPolicy.DecideBoolChange(IsLlamaReady, _savedLlama.VisionProjector, value);
        if (!decision.ShouldWrite) return;
        _savedLlama.VisionProjector = decision.ValueToWrite;
        _llamaDirty.Add(LlamaField.VisionProjector);
        _ = SaveAsync();
    }

    partial void OnLlamaToolsGrammarEnabledChanged(bool value)
    {
        var decision = SettingsSelectionPolicy.DecideBoolChange(IsLlamaReady, _savedLlama.ToolCallingAndGrammar, value);
        if (!decision.ShouldWrite) return;
        _savedLlama.ToolCallingAndGrammar = decision.ValueToWrite;
        _llamaDirty.Add(LlamaField.ToolCallingAndGrammar);
        _ = SaveAsync();
    }

    partial void OnLlamaEmbeddingsRerankEnabledChanged(bool value)
    {
        var decision = SettingsSelectionPolicy.DecideBoolChange(IsLlamaReady, _savedLlama.EmbeddingsAndRerank, value);
        if (!decision.ShouldWrite) return;
        _savedLlama.EmbeddingsAndRerank = decision.ValueToWrite;
        _llamaDirty.Add(LlamaField.EmbeddingsAndRerank);
        _ = SaveAsync();
    }

    partial void OnLlamaRouterModeEnabledChanged(bool value)
    {
        var decision = SettingsSelectionPolicy.DecideBoolChange(IsLlamaReady, _savedLlama.RouterMode, value);
        if (!decision.ShouldWrite) return;
        _savedLlama.RouterMode = decision.ValueToWrite;
        _llamaDirty.Add(LlamaField.RouterMode);
        _ = SaveAsync();
    }

    partial void OnLlamaSpeculativeEnabledChanged(bool value)
    {
        var decision = SettingsSelectionPolicy.DecideBoolChange(IsLlamaReady, _savedLlama.SpeculativeDecoding, value);
        if (!decision.ShouldWrite) return;
        _savedLlama.SpeculativeDecoding = decision.ValueToWrite;
        _llamaDirty.Add(LlamaField.SpeculativeDecoding);
        _ = SaveAsync();
    }

    partial void OnDraftModelIndexChanged(int value)
    {
        if (!_llamaLoading && value >= 0 && _missingDraftIndex >= 0 && value != _missingDraftIndex)
        {
            LlamaDraftMissingNote = "";
            HasLlamaDraftMissingNote = false;
        }

        var decision = SettingsSelectionPolicy.DecideLlamaDraftModelChange(IsLlamaReady, _savedLlama.DraftModelId, value, _draftModelIds);
        if (!decision.ShouldWrite) return;
        _savedLlama.DraftModelId = decision.ValueToWrite;
        _llamaDirty.Add(LlamaField.DraftModelId);
        _ = SaveAsync();
    }

    private void WriteLlamaFeatures(HostSettings next)
    {
        var result = CloneLlama(_current.Llama);
        if (_llamaDirty.Contains(LlamaField.VisionProjector)) result.VisionProjector = _savedLlama.VisionProjector;
        if (_llamaDirty.Contains(LlamaField.ToolCallingAndGrammar)) result.ToolCallingAndGrammar = _savedLlama.ToolCallingAndGrammar;
        if (_llamaDirty.Contains(LlamaField.EmbeddingsAndRerank)) result.EmbeddingsAndRerank = _savedLlama.EmbeddingsAndRerank;
        if (_llamaDirty.Contains(LlamaField.RouterMode)) result.RouterMode = _savedLlama.RouterMode;
        if (_llamaDirty.Contains(LlamaField.SpeculativeDecoding)) result.SpeculativeDecoding = _savedLlama.SpeculativeDecoding;
        if (_llamaDirty.Contains(LlamaField.DraftModelId)) result.DraftModelId = _savedLlama.DraftModelId;
        next.Llama = result;
    }

    private static LlamaFeatureSettings CloneLlama(LlamaFeatureSettings? source)
    {
        var cur = source ?? new LlamaFeatureSettings();
        return new LlamaFeatureSettings
        {
            VisionProjector = cur.VisionProjector,
            ToolCallingAndGrammar = cur.ToolCallingAndGrammar,
            EmbeddingsAndRerank = cur.EmbeddingsAndRerank,
            RouterMode = cur.RouterMode,
            RouterMaxModels = Math.Clamp(cur.RouterMaxModels, 1, 8),
            SpeculativeDecoding = cur.SpeculativeDecoding,
            DraftModelId = cur.DraftModelId,
        };
    }

    private async Task ResetLlamaFeaturesAsync()
    {
        _llamaLoading = true;
        LlamaVisionEnabled = true;
        LlamaToolsGrammarEnabled = true;
        LlamaEmbeddingsRerankEnabled = true;
        LlamaRouterModeEnabled = false;
        LlamaSpeculativeEnabled = false;
        _missingDraftIndex = -1;
        DraftModelIndex = 0;
        LlamaDraftMissingNote = "";
        HasLlamaDraftMissingNote = false;
        _llamaLoading = false;
        _savedLlama = new LlamaFeatureSettings();
        _llamaDirty.UnionWith(Enum.GetValues<LlamaField>());
        OnPropertyChanged(nameof(ShowDraftModelPicker));
        await SaveAsync().ConfigureAwait(false);
    }
}
