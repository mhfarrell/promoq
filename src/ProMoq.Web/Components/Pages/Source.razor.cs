using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using ProMoq.Web.Components.Shared;
using ProMoq.Web.Documents;
using ProMoq.Web.Exams;

namespace ProMoq.Web.Components.Pages;

/// <summary>Source passage view (S2.2.3): the passage highlighted among the other passages on its page.</summary>
public sealed partial class Source : IDisposable
{
    /// <summary>Key for the passage handed from the prerender to the interactive circuit.</summary>
    public const string StateKey = "promoq-source";

    private CancellationTokenSource? _loading;
    private PersistingComponentStateSubscription _persisting;
    private SavedSource? _finished;
    private LoadState _state = LoadState.Loading;
    private SourcePassageView? _view;
    private IReadOnlyList<PagePassage> _passages = [];
    private PageHeader? _header;
    private string? _loadedFor;
    private bool _focusHeading;

    [Inject] private IDocumentLibrary DocumentLibrary { get; set; } = default!;

    [Inject] private ILogger<Source> Logger { get; set; } = default!;

    [Inject] private PersistentComponentState AppState { get; set; } = default!;

    /// <summary>Raw route value; anything that isn't a positive whole number is treated as not found.</summary>
    [Parameter] public string? PassageId { get; set; }

    /// <summary>Raw <c>?attempt=</c> from a review's source link. A string so a malformed value just drops the back link.</summary>
    [SupplyParameterFromQuery(Name = ReviewText.AttemptQuery)]
    public string? AttemptQuery { get; set; }

    /// <summary>Raw <c>?q=</c>: the question number on that review.</summary>
    [SupplyParameterFromQuery(Name = ReviewText.QuestionQuery)]
    public string? QuestionQuery { get; set; }

    /// <summary>"Back to question n" target, or null when the query values don't parse.</summary>
    private string? BackHref { get; set; }

    private string? BackText { get; set; }

    protected override void OnInitialized() => _persisting = AppState.RegisterOnPersisting(PersistAsync);

    // Parameters, not init: navigating from one source to another reuses this instance.
    protected override async Task OnParametersSetAsync()
    {
        (BackHref, BackText) = ReviewText.TryParseReturn(AttemptQuery, QuestionQuery, out var attemptId, out var number)
            ? (ReviewText.QuestionHref(attemptId, number), ReviewText.BackToQuestion(number))
            : (null, null);

        // Load once per passage: a re-render with the same ID (only the query changing, say) keeps the view.
        if (_loadedFor == PassageId)
        {
            return;
        }

        _loadedFor = PassageId;
        await LoadAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!_focusHeading || _header is null)
        {
            return;
        }

        _focusHeading = false;
        try
        {
            await _header.FocusAsync();
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException)
        {
            // Focus is a convenience; the page works without it.
        }
    }

    private async Task RetryAsync()
    {
        // The retry button disappears while loading, so focus moves to the title instead of being lost.
        _focusHeading = true;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        _view = null;
        _passages = [];
        _finished = null;

        if (!long.TryParse(PassageId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
        {
            _state = LoadState.NotFound;
            return;
        }

        // Prerendering loaded this passage already: the circuit reuses it instead of loading again.
        // Taken only once, and the saved value names its passage, so another ID (or a retry) loads as normal.
        if (AppState.TryTakeFromJson<SavedSource>(StateKey, out var saved) && saved?.PassageId == id)
        {
            Show(id, saved.View);
            return;
        }

        _state = LoadState.Loading;
        try
        {
            var view = await DocumentLibrary.GetSourceAsync(id, loading.Token);
            if (loading.IsCancellationRequested)
            {
                return;
            }

            Show(id, view);
        }
        catch (OperationCanceledException) when (loading.IsCancellationRequested)
        {
            // Superseded by a newer load or the page closed.
        }
        catch (Exception ex)
        {
            if (loading.IsCancellationRequested || !ReferenceEquals(loading, _loading))
            {
                // A superseded load failing late (a wrapped cancellation, say) must not replace the newer result.
                return;
            }

            Logger.LogError(ex, "Loading source passage {PassageId} failed", id);
            _state = LoadState.Error;
        }
    }

    /// <summary>Shows a loaded (or restored) passage; null means it was not found.</summary>
    private void Show(long passageId, SourcePassageView? view)
    {
        _view = view;
        _passages = view?.PagePassages.OrderBy(p => p.Position).ToList() ?? [];
        _state = view is null ? LoadState.NotFound : LoadState.Loaded;
        _finished = new SavedSource(passageId, view);
    }

    private Task PersistAsync()
    {
        // Only a finished outcome (found or not found) is handed over; an error loads again on the circuit.
        if (_finished is not null && _state is LoadState.Loaded or LoadState.NotFound)
        {
            PrerenderHandoff.TryPersist(AppState, StateKey, _finished);
        }

        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _persisting.Dispose();
        _loading?.Cancel();
    }

    /// <summary>What the prerender hands the circuit: the passage ID and its view (null when not found).</summary>
    public sealed record SavedSource(long PassageId, SourcePassageView? View);

    private enum LoadState
    {
        Loading,
        NotFound,
        Error,
        Loaded,
    }
}
