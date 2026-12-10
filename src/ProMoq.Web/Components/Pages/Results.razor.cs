using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using ProMoq.Web.Components.Shared;
using ProMoq.Web.Exams;

namespace ProMoq.Web.Components.Pages;

/// <summary>Past attempts (S5.1.1 AC3): submitted attempts with date and score, each linking to its review.</summary>
public sealed partial class Results : IDisposable
{
    /// <summary>Key for the list handed from the prerender to the interactive circuit.</summary>
    public const string StateKey = "promoq-results";

    private readonly CancellationTokenSource _disposed = new();
    private PersistingComponentStateSubscription _persisting;
    private LoadState _state = LoadState.Loading;
    private IReadOnlyList<AttemptSummary> _attempts = [];
    private IQueryable<AttemptSummary> _rows = Enumerable.Empty<AttemptSummary>().AsQueryable();
    private PageHeader? _header;
    private bool _focusHeading;

    [Inject] private IAttemptReview AttemptReview { get; set; } = default!;

    [Inject] private ILogger<Results> Logger { get; set; } = default!;

    [Inject] private PersistentComponentState AppState { get; set; } = default!;

    protected override async Task OnInitializedAsync()
    {
        // Prerendering loads the list once; the circuit reuses it instead of loading (and flashing "Loading") again.
        _persisting = AppState.RegisterOnPersisting(PersistAsync);
        if (AppState.TryTakeFromJson<AttemptSummary[]>(StateKey, out var restored) && restored is not null)
        {
            Show(restored);
            return;
        }

        await LoadAsync();
    }

    private Task PersistAsync()
    {
        // Only a finished load is handed over; a failed or unfinished one loads again on the circuit.
        if (_state == LoadState.Loaded)
        {
            PrerenderHandoff.TryPersist(AppState, StateKey, _attempts);
        }

        return Task.CompletedTask;
    }

    private void Show(IReadOnlyList<AttemptSummary> attempts)
    {
        _attempts = attempts;
        // One queryable per load, so the grid doesn't see new items (and refresh) on every render.
        _rows = _attempts.AsQueryable();
        _state = LoadState.Loaded;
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
        _state = LoadState.Loading;
        _attempts = [];
        try
        {
            Show(await AttemptReview.ListAsync(_disposed.Token));
        }
        catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
        {
            // The page closed.
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Loading the results list failed");
            _state = LoadState.Error;
        }
    }

    public void Dispose()
    {
        _persisting.Dispose();
        _disposed.Cancel();
    }

    private enum LoadState
    {
        Loading,
        Error,
        Loaded,
    }
}
