using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// Capability-gated <c>llama-server</c> engine feature toggles on Settings &gt; Speed and memory.
/// Every toggle is gated by the capabilities probed from the bundled binary (<c>llama-server --help</c>).
/// </summary>
public sealed partial class SettingsViewModel
{
    private bool _llamaLoading;
    private bool _llamaTouched;
    private readonly List<string> _draftModelIds = [""];
    private int _missingDraftIndex = -1;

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

        var draftIdx = string.IsNullOrWhiteSpace(llama.DraftModelId)
            ? 0
            : _draftModelIds.FindIndex(id => string.Equals(id, llama.DraftModelId, StringComparison.Ordinal));
        if (!string.IsNullOrWhiteSpace(llama.DraftModelId) && draftIdx < 0)
        {
            _draftModelIds.Add(llama.DraftModelId);
            DraftModelChoices.Add(_s.Format("Vm_LlamaDraft_Missing", llama.DraftModelId));
            _missingDraftIndex = _draftModelIds.Count - 1;
            DraftModelIndex = _missingDraftIndex;
            LlamaDraftMissingNote = _s.Format("Vm_LlamaDraftMissingNote", llama.DraftModelId);
            HasLlamaDraftMissingNote = true;
        }
        else
        {
            _missingDraftIndex = -1;
            DraftModelIndex = draftIdx >= 0 ? draftIdx : 0;
            LlamaDraftMissingNote = "";
            HasLlamaDraftMissingNote = false;
        }

        var anyUnsupported = !LlamaVisionSupported
            || !LlamaToolsGrammarSupported
            || !LlamaEmbeddingsRerankSupported
            || !LlamaRouterModeSupported
            || !LlamaSpeculativeSupported;
        LlamaFeaturesUnsupportedNote = anyUnsupported ? _s.Get("Vm_LlamaFeaturesUnsupported") : "";
        HasLlamaFeaturesUnsupportedNote = anyUnsupported;

        OnPropertyChanged(nameof(ShowDraftModelPicker));
        _llamaTouched = false;
        _llamaLoading = false;
    }

    partial void OnLlamaVisionEnabledChanged(bool value) => LlamaFeatureEdited();
    partial void OnLlamaToolsGrammarEnabledChanged(bool value) => LlamaFeatureEdited();
    partial void OnLlamaEmbeddingsRerankEnabledChanged(bool value) => LlamaFeatureEdited();
    partial void OnLlamaRouterModeEnabledChanged(bool value) => LlamaFeatureEdited();
    partial void OnLlamaSpeculativeEnabledChanged(bool value) => LlamaFeatureEdited();
    partial void OnDraftModelIndexChanged(int value)
    {
        if (!_llamaLoading && value >= 0)
        {
            if (_missingDraftIndex >= 0 && value != _missingDraftIndex)
            {
                LlamaDraftMissingNote = "";
                HasLlamaDraftMissingNote = false;
            }

            LlamaFeatureEdited();
        }
    }

    private void LlamaFeatureEdited()
    {
        if (_llamaLoading) return;
        _llamaTouched = true;
        _ = SaveAsync();
    }

    private void WriteLlamaFeatures(HostSettings next)
    {
        if (_llamaTouched)
        {
            var draftId = DraftModelIndex > 0 && DraftModelIndex < _draftModelIds.Count
                ? _draftModelIds[DraftModelIndex]
                : null;
            next.Llama = new LlamaFeatureSettings
            {
                VisionProjector = LlamaVisionEnabled,
                ToolCallingAndGrammar = LlamaToolsGrammarEnabled,
                EmbeddingsAndRerank = LlamaEmbeddingsRerankEnabled,
                RouterMode = LlamaRouterModeEnabled,
                RouterMaxModels = Math.Clamp(_current.Llama?.RouterMaxModels ?? 2, 1, 8),
                SpeculativeDecoding = LlamaSpeculativeEnabled,
                DraftModelId = string.IsNullOrWhiteSpace(draftId) ? null : draftId,
            };
        }
        else
        {
            var cur = _current.Llama ?? new LlamaFeatureSettings();
            next.Llama = new LlamaFeatureSettings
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
        _llamaTouched = true;
        OnPropertyChanged(nameof(ShowDraftModelPicker));
        await SaveAsync().ConfigureAwait(false);
    }
}
