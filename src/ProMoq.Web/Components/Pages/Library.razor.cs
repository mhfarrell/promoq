using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;
using ProMoq.Web.Data;
using ProMoq.Web.Documents;

namespace ProMoq.Web.Components.Pages;

/// <summary>
/// Library (S2.1.1, S2.3.1): upload PDFs one at a time, list documents, refreshing while any is processing, and delete
/// them after a confirm.
/// </summary>
public sealed partial class Library : IDisposable
{
    private const string UploadFailedMessage = "Couldn't upload this file. Try again.";
    private const string LoadFailedMessage = "Couldn't load your documents. Try again in a moment.";

    // U+00A0, written as a number so it stays visible in the source.
    private const char NoBreakSpace = (char)0xA0;

    // S6.3.1: the same Fluent-token panel and focus ring as New mock and Sitting.
    private const string PanelClass = MockFlowClasses.Panel;
    private const string FocusClass = MockFlowClasses.Focus;

    private static readonly long MaxMegabytes = UploadLimits.MaxBytes / (1024 * 1024);

    private readonly CancellationTokenSource _disposed = new();
    private readonly List<UploadRow> _uploads = [];
    private readonly SemaphoreSlim _loadGate = new(1, 1);

    private IReadOnlyList<DocumentSummary>? _documents;
    private string? _loadError;
    private string? _batchError;
    private string? _announcement;
    private bool _announceWithSuffix;
    private bool _uploading;
    private bool _rendered;
    private Task? _polling;

    private FluentDialog? _deleteDialog;
    private ElementReference _documentsHeading;
    private DocumentSummary? _pendingDelete;
    private string? _deleteOutcome;
    private bool _deleteOutcomeWithSuffix;
    private bool _deleting;
    private bool _focusHeading;

    [Inject] private IDocumentLibrary DocumentLibrary { get; set; } = default!;

    [Inject] private ILogger<Library> Logger { get; set; } = default!;

    /// <summary>How often the list refreshes while a document is processing. A parameter so tests can shorten it.</summary>
    [Parameter] public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromSeconds(2);

    protected override async Task OnInitializedAsync() => await LoadAsync();

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            // Not during prerender: polling only starts once the page is interactive.
            _rendered = true;
            EnsurePolling();
        }

        if (_focusHeading)
        {
            // After the render that removed the deleted row, so this lands after the dialog's own focus restore.
            _focusHeading = false;
            try
            {
                await _documentsHeading.FocusAsync();
            }
            catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException)
            {
                // Focus is a convenience; the page works without it.
            }
        }
    }

    private async Task AskDeleteAsync(DocumentSummary doc)
    {
        if (_deleting || _deleteDialog is null)
        {
            return;
        }

        _pendingDelete = doc;
        await _deleteDialog.ShowAsync();
    }

    private async Task CancelDeleteAsync()
    {
        _pendingDelete = null;
        if (_deleteDialog is not null)
        {
            await _deleteDialog.HideAsync();
        }
    }

    /// <summary>Escape or a click outside closes the dialog without a choice: nothing is deleted.</summary>
    private void OnDeleteDialogStateChange(DialogEventArgs e)
    {
        if (e.State == DialogState.Closed && !_deleting)
        {
            _pendingDelete = null;
        }
    }

    private async Task ConfirmDeleteAsync()
    {
        // _deleting is set before the first await, so a second activation can't start another delete.
        if (_deleting || _pendingDelete is not { } doc)
        {
            return;
        }

        _deleting = true;

        // Before the first await: Blazor renders a handler only when it first yields, so a status set later wouldn't show
        // while the delete runs. Set directly, not through AnnounceDelete: the outcome that follows always differs from it,
        // and toggling the suffix here too would make each repeated outcome match the last one.
        _deleteOutcome = $"Deleting {doc.Name}…";
        DocumentDeleteResult result;
        try
        {
            if (_deleteDialog is not null)
            {
                await _deleteDialog.HideAsync();
            }

            result = await DocumentLibrary.DeleteAsync(doc.Id, _disposed.Token);
        }
        catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Deleting a document failed");
            result = DocumentDeleteResult.Failed;
        }
        finally
        {
            _deleting = false;
            _pendingDelete = null;
        }

        if (result == DocumentDeleteResult.Failed)
        {
            // The row stays, and the dialog has handed focus back to its Delete button.
            AnnounceDelete(DocumentMessages.DeleteFailed);
            return;
        }

        AnnounceDelete(result == DocumentDeleteResult.Deleted ? $"Deleted {doc.Name}." : DocumentMessages.AlreadyDeleted);

        // Gone either way: drop the row now, so it doesn't linger if the reload fails.
        _documents = _documents?.Where(d => d.Id != doc.Id).ToList();

        // The status announcer may still hold an earlier message about this document (such as "a.pdf: Ready."),
        // which a screen reader could read later. The delete outcome above replaces it.
        _announcement = null;
        _focusHeading = true;
        await LoadAsync();
    }

    private async Task OnFilesChosenAsync(InputFileChangeEventArgs e)
    {
        // Cleared first so a rejected selection never shows next to the previous batch's results.
        _batchError = null;
        _uploads.Clear();
        if (e.FileCount > UploadLimits.MaxFilesPerBatch)
        {
            _batchError = $"Choose up to {UploadLimits.MaxFilesPerBatch} files at a time. Nothing was uploaded.";
            return;
        }

        IReadOnlyList<IBrowserFile> files;
        try
        {
            files = e.GetMultipleFiles(UploadLimits.MaxFilesPerBatch);
        }
        catch (InvalidOperationException)
        {
            _batchError = $"Choose up to {UploadLimits.MaxFilesPerBatch} files at a time. Nothing was uploaded.";
            return;
        }

        _uploads.AddRange(files.Select(f => new UploadRow(f.Name, "Waiting to upload")));
        _uploading = true;
        try
        {
            for (var i = 0; i < files.Count; i++)
            {
                if (_disposed.IsCancellationRequested)
                {
                    return;
                }

                _uploads[i] = _uploads[i] with { Message = "Uploading…" };
                StateHasChanged();
                var (accepted, message) = await UploadOneAsync(files[i]);
                _uploads[i] = _uploads[i] with { Message = message, Accepted = accepted };
            }
        }
        finally
        {
            _uploading = false;
        }

        // Rejections are announced with their reasons, since the per-file rows aren't a live region.
        var rejected = _uploads.Where(u => !u.Accepted).Select(u => $"{u.FileName}: {u.Message}.");
        var summary = $"Upload finished: {_uploads.Count(u => u.Accepted)} of {_uploads.Count} files accepted.";
        await LoadAsync(string.Join(" ", rejected.Prepend(summary)));
    }

    /// <returns>The user-facing outcome for one file. Never throws, so one bad file can't stop the batch.</returns>
    private async Task<(bool Accepted, string Message)> UploadOneAsync(IBrowserFile file)
    {
        // The browser-reported size is only a pre-check to avoid streaming a huge file; the library counts the bytes itself.
        if (file.Size > UploadLimits.MaxBytes)
        {
            return (false, $"Over the {MaxMegabytes} MB limit");
        }

        try
        {
            await using var stream = file.OpenReadStream(UploadLimits.MaxBytes + 1, _disposed.Token);
            var result = await DocumentLibrary.UploadAsync(file.Name, stream, _disposed.Token);
            return result.Accepted ? (true, "Uploaded") : (false, result.Error ?? UploadFailedMessage);
        }
        catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
        {
            return (false, "Cancelled");
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Upload of a file failed");
            return (false, UploadFailedMessage);
        }
    }

    private async Task RetryLoadAsync() => await LoadAsync();

    /// <param name="batchSummary">The finished batch's summary, announced ahead of any status changes this load finds.</param>
    private async Task LoadAsync(string? batchSummary = null)
    {
        if (!await TryEnterAsync())
        {
            return;
        }

        string? changes = null;
        try
        {
            var latest = await DocumentLibrary.ListAsync(_disposed.Token);
            changes = StatusChanges(_documents, latest);
            _documents = latest;
            _loadError = null;
        }
        catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            // Keep the last list on screen; the message offers a retry.
            Logger.LogError(ex, "Listing documents failed");
            _loadError = LoadFailedMessage;
        }
        finally
        {
            _loadGate.Release();
        }

        // One write per load, so status changes found after a batch join its summary instead of replacing it
        // before it renders (and the summary is still announced when the list fails to load).
        var text = string.Join(" ", new[] { batchSummary, changes }.Where(t => !string.IsNullOrEmpty(t)));
        if (text.Length > 0)
        {
            Announce(text);
        }

        EnsurePolling();
    }

    private async Task<bool> TryEnterAsync()
    {
        try
        {
            await _loadGate.WaitAsync(_disposed.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private void EnsurePolling()
    {
        if (_rendered && _polling is null && !_disposed.IsCancellationRequested && _documents?.Any(IsActive) == true)
        {
            _polling = PollAsync();
        }
    }

    private async Task PollAsync()
    {
        try
        {
            using var timer = new PeriodicTimer(RefreshInterval);
            while (await timer.WaitForNextTickAsync(_disposed.Token))
            {
                await InvokeAsync(async () =>
                {
                    // Skipped during a batch (the list reloads when it ends), so listing never overlaps an upload.
                    if (_uploading)
                    {
                        return;
                    }

                    await LoadAsync();
                    StateHasChanged();
                });

                // A failed refresh keeps polling (it may be transient); stop once nothing is processing.
                if (_loadError is null && _documents?.Any(IsActive) != true)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Page closed.
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Refreshing the document list failed");
        }
        finally
        {
            _polling = null;
        }
    }

    /// <summary>Sets the live region's text so that it is always read out, even when it repeats the last message.</summary>
    private void Announce(string text) => _announcement = Alternate(text, ref _announceWithSuffix);

    /// <summary>The visible delete outcome, read out like <see cref="Announce"/> even when it repeats.</summary>
    private void AnnounceDelete(string text) => _deleteOutcome = Alternate(text, ref _deleteOutcomeWithSuffix);

    private static string Alternate(string text, ref bool withSuffix)
    {
        // A live region only speaks when its DOM text changes, so every other message gets a trailing no-break
        // space, which screen readers don't read.
        withSuffix = !withSuffix;
        return withSuffix ? text + NoBreakSpace : text;
    }

    /// <returns>The finished documents whose status changed, as one message, or null when there are none.</returns>
    private static string? StatusChanges(IReadOnlyList<DocumentSummary>? before, IReadOnlyList<DocumentSummary> after)
    {
        if (before is null)
        {
            return null;
        }

        var previous = before.ToDictionary(d => d.Id, d => d.Status);
        var changes = after
            .Where(d => previous.TryGetValue(d.Id, out var old) && old != d.Status && !IsActive(d))
            .Select(d => $"{d.Name}: {StatusText(d)}.")
            .ToList();
        return changes.Count > 0 ? string.Join(" ", changes) : null;
    }

    private static bool IsActive(DocumentSummary doc) =>
        doc.Status is DocumentStatus.Pending or DocumentStatus.Processing;

    private static string PagesText(DocumentSummary doc) =>
        doc.PageCount is { } pages ? $"{pages:N0} {(pages == 1 ? "page" : "pages")}" : "Pages: not known yet";

    private static string StatusText(DocumentSummary doc) => doc.Status switch
    {
        DocumentStatus.Ready => "Ready",
        DocumentStatus.Failed => $"Failed ({(string.IsNullOrWhiteSpace(doc.FailureReason) ? "unknown reason" : doc.FailureReason)})",
        _ when doc.PageCount is > 0 => $"Processing, {doc.PagesProcessed:N0} of {doc.PageCount:N0} pages",
        _ => "Processing",
    };

    // S6.3.1: the visible status is a badge with a fixed word (badges don't wrap) plus a detail that wraps.
    // StatusText above stays the announcer's wording.
    private static string BadgeText(DocumentSummary doc) => doc.Status switch
    {
        DocumentStatus.Ready => "Ready",
        DocumentStatus.Failed => "Failed",
        _ => "Processing",
    };

    private static BadgeColor BadgeColorOf(DocumentSummary doc) => doc.Status switch
    {
        DocumentStatus.Ready => BadgeColor.Success,
        DocumentStatus.Failed => BadgeColor.Danger,
        _ => BadgeColor.Brand,
    };

    /// <returns>The failure reason, or pages processed so far, or null when the badge says it all.</returns>
    private static string? StatusDetail(DocumentSummary doc) => doc.Status switch
    {
        DocumentStatus.Ready => null,
        DocumentStatus.Failed => string.IsNullOrWhiteSpace(doc.FailureReason) ? "Unknown reason" : doc.FailureReason,
        _ when doc.PageCount is > 0 => $"{doc.PagesProcessed:N0} of {doc.PageCount:N0} pages processed",
        _ => null,
    };

    private static int BarValue(DocumentSummary doc) => Math.Clamp(doc.PagesProcessed, 0, doc.PageCount ?? 0);

    public void Dispose() =>
        // Cancel only: the source has no timer to release, and disposing it would make later reads of Token
        // (an upload still unwinding) throw ObjectDisposedException.
        _disposed.Cancel();

    private sealed record UploadRow(string FileName, string Message, bool Accepted = false);
}
