using System.Globalization;
using Microsoft.AspNetCore.Components;
using ProMoq.Web.Documents;

namespace ProMoq.Web.Components.Pages;

/// <summary>Source passage view (S2.2.3): the passage highlighted among the other passages on its page.</summary>
public sealed partial class Source : IDisposable
{
    private CancellationTokenSource? _loading;
    private LoadState _state = LoadState.Loading;
    private SourcePassageView? _view;
    private IReadOnlyList<PagePassage> _passages = [];

    [Inject] private IDocumentLibrary DocumentLibrary { get; set; } = default!;

    [Inject] private ILogger<Source> Logger { get; set; } = default!;

    /// <summary>Raw route value; anything that isn't a positive whole number is treated as not found.</summary>
    [Parameter] public string? PassageId { get; set; }

    // Parameters, not init: navigating from one source to another reuses this instance.
    protected override async Task OnParametersSetAsync() => await LoadAsync();

    private async Task RetryAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        _view = null;
        _passages = [];

        if (!long.TryParse(PassageId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
        {
            _state = LoadState.NotFound;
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

            _view = view;
            _passages = view?.PagePassages.OrderBy(p => p.Position).ToList() ?? [];
            _state = view is null ? LoadState.NotFound : LoadState.Loaded;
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

    public void Dispose() => _loading?.Cancel();

    private enum LoadState
    {
        Loading,
        NotFound,
        Error,
        Loaded,
    }
}
