using Microsoft.AspNetCore.Components;
using ProMoq.Web.Exams;

namespace ProMoq.Web.Components.Pages;

/// <summary>Past attempts (S5.1.1 AC3): submitted attempts with date and score, each linking to its review.</summary>
public sealed partial class Results : IDisposable
{
    private readonly CancellationTokenSource _disposed = new();
    private LoadState _state = LoadState.Loading;
    private IReadOnlyList<AttemptSummary> _attempts = [];

    [Inject] private IAttemptReview AttemptReview { get; set; } = default!;

    [Inject] private ILogger<Results> Logger { get; set; } = default!;

    protected override async Task OnInitializedAsync() => await LoadAsync();

    private async Task RetryAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        _state = LoadState.Loading;
        _attempts = [];
        try
        {
            _attempts = await AttemptReview.ListAsync(_disposed.Token);
            _state = LoadState.Loaded;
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

    public void Dispose() => _disposed.Cancel();

    private enum LoadState
    {
        Loading,
        Error,
        Loaded,
    }
}
