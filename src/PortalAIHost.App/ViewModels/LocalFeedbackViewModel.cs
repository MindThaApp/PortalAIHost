using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One row in Settings > Privacy > Feedback &amp; learning.</summary>
public sealed record LocalFeedbackRow(
    string Id,
    string RatingGlyph,
    string RatingLabel,
    string MetaLine,
    string Reason,
    string Snippet,
    bool HasReason,
    bool HasSnippet,
    LocalFeedbackEntry Entry);

/// <summary>
/// View model for Settings > Privacy > Feedback &amp; learning: displays locally stored Try it ratings
/// and lets the user remove individual entries or clear all stored feedback.
/// </summary>
public sealed partial class LocalFeedbackViewModel : ObservableObject, IDisposable
{
    private const string ThumbUpGlyph = "\uE8E1";
    private const string ThumbDownGlyph = "\uE8E0";

    private readonly ILocalFeedbackStore _store;
    private readonly IUiDispatcher _ui;
    private readonly IStrings _s;
    private bool _disposed;

    public LocalFeedbackViewModel(ILocalFeedbackStore store, IUiDispatcher ui, IStrings strings)
    {
        _store = store;
        _ui = ui;
        _s = strings;
        _store.Changed += OnStoreChanged;
        Reload();
    }

    public ObservableCollection<LocalFeedbackRow> Items { get; } = [];

    [ObservableProperty] private string _summaryText = "";
    [ObservableProperty] private bool _hasItems;
    [ObservableProperty] private bool _isEmpty = true;

    public void Reload()
    {
        var entries = _store.Load();
        Items.Clear();
        var positive = 0;
        var negative = 0;
        foreach (var e in entries)
        {
            var isPos = e.Rating == LocalFeedbackRating.Positive;
            if (isPos) positive++;
            else negative++;

            var ratingLabel = isPos ? _s.Get("Vm_LocalFeedbackPositive") : _s.Get("Vm_LocalFeedbackNegative");
            var when = e.CreatedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
            var model = string.IsNullOrWhiteSpace(e.ModelName) ? e.ResultKind : $"{e.ModelName} ({e.ResultKind})";
            var meta = _s.Format("Vm_LocalFeedbackMeta", when, model);
            var reason = e.Reason ?? "";
            var snippet = e.Snippet ?? "";
            Items.Add(new LocalFeedbackRow(
                e.Id,
                isPos ? ThumbUpGlyph : ThumbDownGlyph,
                ratingLabel,
                meta,
                reason,
                snippet,
                reason.Length > 0,
                snippet.Length > 0,
                e));
        }

        HasItems = Items.Count > 0;
        IsEmpty = !HasItems;
        SummaryText = Items.Count == 0
            ? _s.Get("Vm_LocalFeedbackEmpty")
            : _s.Format("Vm_LocalFeedbackSummary", Items.Count, positive, negative);
        ClearAllCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void RemoveItem(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        _store.Remove(id);
    }

    private bool CanClearAll() => HasItems;

    [RelayCommand(CanExecute = nameof(CanClearAll))]
    private void ClearAll()
    {
        _store.Clear();
    }

    private void OnStoreChanged()
    {
        if (_disposed) return;
        _ui.Post(() =>
        {
            if (!_disposed) Reload();
        });
    }

    public void Dispose()
    {
        _disposed = true;
        _store.Changed -= OnStoreChanged;
    }
}
