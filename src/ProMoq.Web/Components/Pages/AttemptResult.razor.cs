using Microsoft.AspNetCore.Components;
using ProMoq.Web.Exams;

namespace ProMoq.Web.Components.Pages;

/// <summary>
/// One submitted attempt's review (S5.1.1 AC1-AC2, S5.1.2): the score, every question marked, and on expanding a
/// question the answers, the explanation and links to its supporting sources.
/// </summary>
public sealed partial class AttemptResult : IDisposable
{
    private CancellationTokenSource? _loading;
    private Guid? _loadedFor;
    private LoadState _state = LoadState.Loading;
    private AttemptReview? _review;

    [Inject] private IAttemptReview AttemptReviews { get; set; } = default!;

    [Inject] private ILogger<AttemptResult> Logger { get; set; } = default!;

    [Parameter] public Guid AttemptId { get; set; }

    protected override async Task OnParametersSetAsync()
    {
        // A re-render with the same ID keeps the page (and any open questions) as it is.
        if (_loadedFor == AttemptId)
        {
            return;
        }

        _loadedFor = AttemptId;
        await LoadAsync();
    }

    private async Task RetryAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        var attemptId = AttemptId;
        _review = null;
        _state = LoadState.Loading;
        try
        {
            var result = await AttemptReviews.GetAsync(attemptId, loading.Token);
            if (!ReferenceEquals(loading, _loading))
            {
                return;
            }

            (_state, _review) = result.Status switch
            {
                AttemptReviewStatus.Found when result.Review is { } review => (LoadState.Loaded, review),
                AttemptReviewStatus.NotFound => (LoadState.NotFound, null),
                AttemptReviewStatus.NotSubmitted => (LoadState.NotSubmitted, null),
                _ => (LoadState.Error, null),
            };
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

    /// <summary>The option's text, or null when there is no such option (unanswered, or a bad stored index).</summary>
    private static string? OptionText(ReviewQuestion question, int? index) =>
        index is { } i && i >= 0 && i < question.Options.Count ? question.Options[i] : null;

    public void Dispose() => _loading?.Cancel();

    private enum LoadState
    {
        Loading,
        Error,
        NotFound,
        NotSubmitted,
        Loaded,
    }
}
