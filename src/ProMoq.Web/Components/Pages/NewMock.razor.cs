using Microsoft.AspNetCore.Components;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;
using ProMoq.Web.Data;
using ProMoq.Web.Mocks;

namespace ProMoq.Web.Components.Pages;

/// <summary>
/// New mock (S4.1.1 setup, S3.2.4 progress): choose a count, Generate, then poll progress until the mock is ready.
/// The mock ID lives in the URL (<c>?mock={id}</c>) so a refresh resumes the progress view.
/// </summary>
public sealed partial class NewMock : IDisposable
{
    private const int DefaultCount = 10;
    private const string LoadFailedMessage = "Couldn't check your material. Try again in a moment.";
    private const string StartFailedMessage = "Couldn't start generating. Try again in a moment.";
    private const string ProgressFailedMessage = "Couldn't check progress. Still trying…";
    private const string ProgressStoppedMessage = "Couldn't check progress, so we've stopped trying. Generation may still be running.";

    /// <summary>Consecutive failed progress checks before polling stops and "Check again" shows.</summary>
    public const int MaxProgressFailures = 30;

    // U+00A0, written as a number so it stays visible in the source.
    private const char NoBreakSpace = (char)0xA0;

    private readonly CancellationTokenSource _disposed = new();

    private bool _initialized;
    private string? _mockParameter;
    private Guid? _mockId;

    // Setup state.
    private int? _possible;
    private string? _loadError;
    // Nullable so a cleared field reads as "no number" rather than silently keeping the last one.
    private int? _count = DefaultCount;
    private bool _countInvalid;
    private string? _startError;
    private bool _starting;

    // Progress state.
    private MockProgress? _progress;
    private bool _notFound;
    private string? _progressError;
    private int _progressFailures;
    private bool _progressStopped;
    private string? _announcement;
    private bool _announceWithSuffix;

    private ElementReference _heading;
    private bool _focusHeading;
    private bool _rendered;
    private Task? _polling;
    private CancellationTokenSource? _pollStop;

    [Inject] private IMockGenerator Generator { get; set; } = default!;

    [Inject] private NavigationManager Navigation { get; set; } = default!;

    [Inject] private ILogger<NewMock> Logger { get; set; } = default!;

    /// <summary>The mock being generated, from <c>?mock=</c>. A string so a malformed value shows "not found" instead of failing.</summary>
    [SupplyParameterFromQuery(Name = "mock")]
    public string? MockQuery { get; set; }

    /// <summary>How often progress refreshes while generating. A parameter so tests can shorten it.</summary>
    [Parameter] public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromSeconds(1);

    private const string PanelClass = MockFlowClasses.Panel;
    private const string FocusClass = MockFlowClasses.Focus;

    private int MaxCount => Math.Min(IMockGenerator.MaxQuestions, _possible ?? 0);

    private bool EnoughMaterial => _possible is { } possible && possible >= IMockGenerator.MinQuestions;

    private string NotEnoughText => _possible switch
    {
        0 or null => "You need at least one Ready document to generate a mock. If your documents are already Ready, they were processed with a different embedding provider or model: upload them again, or reset with docker compose down -v (this deletes all documents and mocks).",
        var n => $"Only {n} {(n == 1 ? "question is" : "questions are")} possible from your material; a mock needs at least {IMockGenerator.MinQuestions}. Add more documents first.",
    };

    private bool InProgressView => _mockParameter is not null;

    private string HeadingText => _progress switch
    {
        _ when !InProgressView => "Set up your mock",
        _ when _notFound => "Mock not found",
        null or { Status: MockStatus.Generating } => "Generating your mock",
        { CanStart: true } => "Your mock is ready",
        _ => "Couldn't generate your mock",
    };

    private bool Generating => _progress?.Status == MockStatus.Generating;

    /// <summary>Green once startable, red once failed, the default colour while generating.</summary>
    private static ProgressState? BarState(MockProgress p) => p switch
    {
        { Status: MockStatus.Generating } => null,
        { CanStart: true } => ProgressState.Success,
        _ => ProgressState.Error,
    };

    // The bar needs Max above 0 and Value within it.
    private static int BarMax(MockProgress p) => Math.Max(1, p.Requested);

    private static int BarValue(MockProgress p) => Math.Clamp(p.Passed, 0, BarMax(p));

    protected override async Task OnParametersSetAsync()
    {
        // Same-page navigation (after Generate, or "Try again") re-supplies the query; act only when it changed.
        if (_initialized && MockQuery == _mockParameter)
        {
            return;
        }

        _focusHeading = _initialized;
        _initialized = true;
        _mockParameter = MockQuery;
        StopPolling();
        ResetProgress();

        if (_mockParameter is null)
        {
            _mockId = null;
            await LoadPossibleAsync();
            return;
        }

        if (!Guid.TryParse(_mockParameter, out var id))
        {
            _mockId = null;
            _notFound = true;
            return;
        }

        _mockId = id;
        await RefreshProgressAsync(id);
        EnsurePolling();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            // Not during prerender: polling only starts once the page is interactive.
            _rendered = true;
            EnsurePolling();
        }
        else if (_focusHeading)
        {
            // The view swapped (setup to progress, or back): move focus to its heading so it isn't lost to <body>.
            _focusHeading = false;
            try
            {
                await _heading.FocusAsync();
            }
            catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException)
            {
                // Focus is a convenience; the page works without it.
            }
        }
    }

    private async Task LoadPossibleAsync()
    {
        try
        {
            _possible = await Generator.CountPossibleAsync(_disposed.Token);
            _loadError = null;
            _count = Math.Min(DefaultCount, MaxCount);
        }
        catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Counting possible questions failed");
            _loadError = LoadFailedMessage;
        }
    }

    private async Task RetryLoadAsync()
    {
        _loadError = null;
        _possible = null;
        await LoadPossibleAsync();
    }

    private async Task GenerateAsync()
    {
        // Set before any await, so a second click can't start a second mock.
        if (_starting || !EnoughMaterial)
        {
            return;
        }

        _startError = null;
        _countInvalid = _count is not { } count || count < IMockGenerator.MinQuestions || count > MaxCount;
        if (_countInvalid)
        {
            _startError = $"Choose between {IMockGenerator.MinQuestions} and {MaxCount} questions.";
            return;
        }

        var requested = _count!.Value;
        _starting = true;
        try
        {
            var result = await Generator.StartAsync(requested, _disposed.Token);
            if (result.MockId is not { } id)
            {
                // The refusal says how many are possible now; re-bound the input (or show "not enough") to match.
                _possible = result.Possible;
                _count = Math.Min(requested, MaxCount);
                _startError = string.IsNullOrWhiteSpace(result.Error)
                    ? $"Only {result.Possible} questions are possible right now."
                    : result.Error;
                return;
            }

            // Show the progress view straight away; the URL change below then finds nothing new to do.
            _mockParameter = id.ToString();
            _mockId = id;
            ResetProgress();
            _progress = new MockProgress(id, MockStatus.Generating, requested, 0, 0, 0, null);
            _focusHeading = true;
            Navigation.NavigateTo(Navigation.GetUriWithQueryParameter("mock", _mockParameter), replace: true);
            await RefreshProgressAsync(id);
            EnsurePolling();
        }
        catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Starting a mock failed");
            _startError = StartFailedMessage;
        }
        finally
        {
            _starting = false;
        }
    }

    /// <summary>Back to setup: drops <c>?mock=</c>, which reloads the possible count.</summary>
    private void StartOver() =>
        Navigation.NavigateTo(Navigation.GetUriWithQueryParameter("mock", (string?)null));

    private async Task RefreshProgressAsync(Guid id)
    {
        MockProgress? latest;
        try
        {
            latest = await Generator.GetProgressAsync(id, _disposed.Token);
        }
        catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            // Keep the last counts on screen and keep polling; it may be transient. Log only the first of a run.
            if (_mockId == id)
            {
                _progressFailures++;
                if (_progressFailures == 1)
                {
                    Logger.LogWarning(ex, "Checking mock progress failed; retrying");
                }

                // After a long run of failures, stop and let the user retry rather than polling for ever.
                _progressStopped = _progressFailures >= MaxProgressFailures;
                _progressError = _progressStopped ? ProgressStoppedMessage : ProgressFailedMessage;
                if (_progressFailures == MaxProgressFailures)
                {
                    // Announce the stop once, on the transition, so screen-reader users know polling gave up.
                    Announce(ProgressStoppedMessage);
                }
            }

            return;
        }

        // A result for a mock the page has since moved away from is dropped.
        if (_mockId != id)
        {
            return;
        }

        _progressError = null;
        _progressFailures = 0;
        _progressStopped = false;
        if (latest is null)
        {
            _progress = null;
            _notFound = true;
            return;
        }

        var wasGenerating = _progress?.Status == MockStatus.Generating;
        var passedBefore = _progress?.Passed;
        _progress = latest;
        if (latest.Status != MockStatus.Generating && (wasGenerating || passedBefore is null))
        {
            Announce(FinishedText(latest));
        }
        else if (latest.Status == MockStatus.Generating && latest.Passed != passedBefore)
        {
            Announce(ReadyText(latest));
        }
    }

    private void EnsurePolling()
    {
        // Also polls when the first check failed (no counts yet), so a resumed page recovers on its own.
        var unsettled = !_progressStopped && (Generating || (_progress is null && _progressError is not null && !_notFound));
        if (_rendered && _polling is null && !_disposed.IsCancellationRequested && _mockId is { } id && unsettled)
        {
            _pollStop = CancellationTokenSource.CreateLinkedTokenSource(_disposed.Token);
            _polling = PollAsync(id, _pollStop);
        }
    }

    private async Task PollAsync(Guid id, CancellationTokenSource stop)
    {
        try
        {
            using var timer = new PeriodicTimer(RefreshInterval);
            while (await timer.WaitForNextTickAsync(stop.Token))
            {
                var keepGoing = false;
                await InvokeAsync(async () =>
                {
                    if (stop.IsCancellationRequested || _mockId != id)
                    {
                        return;
                    }

                    await RefreshProgressAsync(id);
                    keepGoing = _mockId == id && (Generating || _progressError is not null) && !_notFound && !_progressStopped;
                    StateHasChanged();
                });

                if (!keepGoing)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Page closed, or the page moved to another mock.
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Polling mock progress failed");
        }
        finally
        {
            if (ReferenceEquals(_pollStop, stop))
            {
                _polling = null;
                _pollStop = null;
            }

            // Not disposed: Dispose or StopPolling may still cancel it from the renderer's thread.
        }
    }

    /// <summary>"Check again" after polling gave up: a fresh run of attempts, starting now.</summary>
    private async Task CheckAgainAsync()
    {
        if (_mockId is not { } id)
        {
            return;
        }

        // The Check again button disappears on this render; move focus to the heading so it isn't lost.
        _focusHeading = true;
        _progressFailures = 0;
        _progressStopped = false;
        _progressError = ProgressFailedMessage;
        await RefreshProgressAsync(id);
        EnsurePolling();
    }

    private void StopPolling()
    {
        _pollStop?.Cancel();
        _pollStop = null;
        _polling = null;
    }

    private void ResetProgress()
    {
        _progress = null;
        _notFound = false;
        _progressError = null;
        _progressFailures = 0;
        _progressStopped = false;
        _startError = null;
    }

    /// <summary>Sets the live region's text so that it is always read out, even when it repeats the last message.</summary>
    private void Announce(string text)
    {
        _announceWithSuffix = !_announceWithSuffix;
        _announcement = _announceWithSuffix ? text + NoBreakSpace : text;
    }

    private static string ReadyText(MockProgress p) => $"{p.Passed} / {p.Requested} ready";

    private static string RejectedText(MockProgress p) =>
        $"{p.Rejected} {(p.Rejected == 1 ? "question" : "questions")} skipped or rejected";

    private static string PassedText(MockProgress p) => $"{p.Passed} of {p.Requested} questions passed checks.";

    private static string FailureText(MockProgress p) =>
        string.IsNullOrWhiteSpace(p.FailureReason) ? "Generation failed for an unknown reason." : p.FailureReason;

    private static string FinishedText(MockProgress p) => p switch
    {
        { CanStart: true } when p.Passed < p.Requested => $"Your mock is ready. {PassedText(p)}",
        { CanStart: true } => "Your mock is ready.",
        { Status: MockStatus.Failed } => $"Generation failed. {FailureText(p)}",
        _ => "No questions passed checks, so this mock can't be started.",
    };

    public void Dispose()
    {
        // Cancel only, as in Library: a poll still unwinding may read the token.
        _pollStop?.Cancel();
        _disposed.Cancel();
    }
}
