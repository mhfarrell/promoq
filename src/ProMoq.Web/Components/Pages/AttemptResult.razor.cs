using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using ProMoq.Web.Components.Shared;
using ProMoq.Web.Exams;

namespace ProMoq.Web.Components.Pages;

/// <summary>
/// One submitted attempt's review (S5.1.1 AC1-AC2, S5.1.2): the score, every question marked, and on expanding a
/// question the answers, the explanation and links to its supporting sources.
/// </summary>
public sealed partial class AttemptResult : IDisposable
{
    /// <summary>Key for the outcome handed from the prerender to the interactive circuit.</summary>
    public const string StateKey = "promoq-attempt-review";

    private CancellationTokenSource? _loading;
    private PersistingComponentStateSubscription _persisting;
    private AttemptReviewResult? _finished;
    private Guid? _loadedFor;
    private LoadState _state = LoadState.Loading;
    private AttemptReview? _review;
    private PageHeader? _header;
    private ElementReference _returnSummary;
    private int? _returnTo;
    private FocusTarget _focus;

    [Inject] private IAttemptReview AttemptReviews { get; set; } = default!;

    [Inject] private NavigationManager Navigation { get; set; } = default!;

    [Inject] private ILogger<AttemptResult> Logger { get; set; } = default!;

    [Parameter] public Guid AttemptId { get; set; }

    [Inject] private PersistentComponentState AppState { get; set; } = default!;

    protected override void OnInitialized() => _persisting = AppState.RegisterOnPersisting(PersistAsync);

    protected override async Task OnParametersSetAsync()
    {
        // A re-render with the same ID keeps the page (and any open questions) as it is.
        if (_loadedFor == AttemptId)
        {
            return;
        }

        _loadedFor = AttemptId;

        // Prerendering loaded this attempt already: the circuit reuses it instead of loading (and collapsing) again.
        // The saved value names its attempt, so a different ID never shows it.
        if (AppState.TryTakeFromJson<SavedReview>(StateKey, out var saved) && saved?.AttemptId == AttemptId)
        {
            Show(saved.Result);
            return;
        }

        await LoadAsync();
    }

    private Task PersistAsync()
    {
        // Only a finished outcome is handed over; an error or an unfinished load loads again on the circuit.
        if (_finished is not null && _loadedFor is { } attemptId)
        {
            PrerenderHandoff.TryPersist(AppState, StateKey, new SavedReview(attemptId, _finished));
        }

        return Task.CompletedTask;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        var target = _focus;
        _focus = FocusTarget.None;
        try
        {
            switch (target)
            {
                case FocusTarget.Heading when _header is not null:
                    await _header.FocusAsync();
                    break;
                case FocusTarget.Question when _returnSummary.Context is not null:
                    // Focusing the summary also scrolls the question into view.
                    await _returnSummary.FocusAsync();
                    break;
            }
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException)
        {
            // Focus is a convenience; the page works without it.
        }
    }

    private async Task RetryAsync()
    {
        // The retry button disappears while loading, so focus moves to the title instead of being lost.
        _focus = FocusTarget.Heading;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        var attemptId = AttemptId;
        _review = null;
        _finished = null;
        _returnTo = null;
        _state = LoadState.Loading;
        try
        {
            var result = await AttemptReviews.GetAsync(attemptId, loading.Token);
            if (!ReferenceEquals(loading, _loading))
            {
                return;
            }

            Show(result);
        }
        catch (OperationCanceledException) when (loading.IsCancellationRequested)
        {
            // Superseded by a newer load or the page closed.
        }
        catch (Exception ex)
        {
            if (loading.IsCancellationRequested || !ReferenceEquals(loading, _loading))
            {
                return;
            }

            Logger.LogError(ex, "Loading the review of attempt {AttemptId} failed", attemptId);
            _state = LoadState.Error;
        }
    }

    /// <summary>Shows a loaded (or restored) outcome, then opens the question a "#question-n" fragment asks for.</summary>
    private void Show(AttemptReviewResult result)
    {
        (_state, _review) = result.Status switch
        {
            AttemptReviewStatus.Found when result.Review is { } review => (LoadState.Loaded, review),
            AttemptReviewStatus.NotFound => (LoadState.NotFound, null),
            AttemptReviewStatus.NotSubmitted => (LoadState.NotSubmitted, null),
            _ => (LoadState.Error, null),
        };
        _finished = _state == LoadState.Error ? null : result;

        // Back from a source ("#question-n"): open that question and move focus to it once it has rendered.
        // Run on every successful load or restore (the prerender never sees the fragment, so it is never saved),
        // and so a retry after a failed first load still returns to it.
        // The fragment is parsed to a number; nothing from it is rendered.
        var requested = ReviewText.QuestionFromFragment(new Uri(Navigation.Uri).Fragment);
        _returnTo = requested is { } n && _review?.Questions.Any(q => q.Number == n) == true ? n : null;
        if (_returnTo is not null)
        {
            _focus = FocusTarget.Question;
        }
    }

    /// <summary>The option's text, or null when there is no such option (unanswered, or a bad stored index).</summary>
    private static string? OptionText(ReviewQuestion question, int? index) =>
        index is { } i && i >= 0 && i < question.Options.Count ? question.Options[i] : null;

    public void Dispose()
    {
        _persisting.Dispose();
        _loading?.Cancel();
    }

    /// <summary>What the prerender hands the circuit: the outcome and the attempt it belongs to.</summary>
    public sealed record SavedReview(Guid AttemptId, AttemptReviewResult Result);

    private enum LoadState
    {
        Loading,
        Error,
        NotFound,
        NotSubmitted,
        Loaded,
    }

    private enum FocusTarget
    {
        None,
        Heading,
        Question,
    }
}
