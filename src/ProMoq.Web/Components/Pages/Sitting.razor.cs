using Microsoft.AspNetCore.Components;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;
using ProMoq.Web.Exams;

namespace ProMoq.Web.Components.Pages;

/// <summary>
/// Sitting a mock (S4.1.2, S4.1.3): one question at a time, answers saved as they're chosen, then submit and see the
/// score. Starting is idempotent server-side, so the prerender and the interactive render can both call it.
/// </summary>
public sealed partial class Sitting : IDisposable
{
    // U+00A0, written as a number so it stays visible in the source.
    private const char NoBreakSpace = (char)0xA0;

    private readonly CancellationTokenSource _disposed = new();

    // Per question number: what the radios show, and what the server last confirmed.
    private readonly Dictionary<int, int?> _shown = [];
    private readonly Dictionary<int, int?> _saved = [];
    // Per question number: the stamp of the newest save, so only its outcome can revert the radios.
    private readonly Dictionary<int, int> _latestSave = [];

    private Guid? _loadedFor;
    private Guid? _attemptId;
    private AttemptView? _view;
    private int _index;
    private string? _refusal;
    private StartAttemptStatus? _refusalStatus;
    private string? _loadError;
    private string? _saveError;
    private string? _submitError;
    private bool _lockedNotice;
    // A queued save already found the attempt locked and started a reload; later Locked results mustn't start another.
    private bool _lockedReload;
    private bool _confirming;
    private int _confirmCount;
    private bool _submitting;
    // Submit pressed, waiting for pending saves before counting the gaps.
    private bool _preparing;
    private int _saveStamp;
    // Saves run one after another, so the server sees them in the order they were chosen.
    private Task _saveTail = Task.CompletedTask;
    private string? _announcement;
    private bool _announceWithSuffix;

    private ElementReference _heading;
    private ElementReference _confirmText;
    private FluentButton? _submitButton;
    private FocusTarget _focus;

    private enum FocusTarget
    {
        None,
        Heading,
        ConfirmText,
        SubmitButton,
    }

    [Inject] private IExamSitting ExamSitting { get; set; } = default!;

    [Inject] private ILogger<Sitting> Logger { get; set; } = default!;

    [Parameter] public Guid MockId { get; set; }

    private const string PanelClass = MockFlowClasses.Panel;
    private const string FocusClass = MockFlowClasses.Focus;
    private const string LinkClass = MockFlowClasses.Link;

    /// <summary>
    /// One option as a large tap target: the whole label is the hit area, at least 48px tall. The checked option takes the
    /// Fluent brand stroke and background, so the choice shows beyond the small radio itself.
    /// </summary>
    private const string OptionClass =
        "flex min-h-12 min-w-0 cursor-pointer items-start gap-3 rounded-[var(--borderRadiusMedium)] border border-solid " +
        "border-[var(--colorNeutralStroke1)] p-3 hover:bg-[var(--colorNeutralBackground1Hover)] " +
        "has-checked:border-[var(--colorBrandStroke1)] has-checked:bg-[var(--colorBrandBackground2)] " +
        "has-disabled:cursor-default";

    /// <summary>Questions with a choice showing (saved or still saving).</summary>
    private int AnsweredCount => _view?.Questions.Count(q => Selected(q.Number) is not null) ?? 0;

    private string AnsweredText => $"{AnsweredCount} of {_view?.Questions.Count ?? 0} answered";

    private string HeadingText
    {
        get
        {
            if (_refusal is not null)
            {
                return "Can't start this mock";
            }

            if (_loadError is not null)
            {
                return "Couldn't load this mock";
            }

            if (_view is null)
            {
                return "Loading your mock";
            }

            if (_view.Submitted)
            {
                return "Mock submitted";
            }

            return _view.Questions.Count == 0
                ? "Can't start this mock"
                : $"Question {_index + 1} of {_view.Questions.Count}";
        }
    }

    protected override async Task OnParametersSetAsync()
    {
        // Act only when the mock changed; a re-render with the same ID keeps the sitting as it is.
        if (_loadedFor == MockId)
        {
            return;
        }

        if (_loadedFor is not null)
        {
            _focus = FocusTarget.Heading;
        }

        _loadedFor = MockId;
        Reset();
        await LoadAsync(MockId);
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        var target = _focus;
        _focus = FocusTarget.None;
        try
        {
            switch (target)
            {
                case FocusTarget.Heading:
                    await _heading.FocusAsync();
                    break;
                case FocusTarget.ConfirmText:
                    await _confirmText.FocusAsync();
                    break;
                case FocusTarget.SubmitButton when _submitButton is not null:
                    await _submitButton.Element.FocusAsync();
                    break;
            }
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException)
        {
            // Focus is a convenience; the page works without it.
        }
    }

    private void Reset()
    {
        _attemptId = null;
        _view = null;
        _index = 0;
        _refusal = null;
        _refusalStatus = null;
        _loadError = null;
        _saveError = null;
        _submitError = null;
        _lockedNotice = false;
        _lockedReload = false;
        _confirming = false;
        _shown.Clear();
        _saved.Clear();
        _latestSave.Clear();
    }

    private async Task LoadAsync(Guid mockId)
    {
        try
        {
            var start = await ExamSitting.StartAsync(mockId, _disposed.Token);
            if (MockId != mockId)
            {
                return;
            }

            if (!start.Started)
            {
                _refusalStatus = start.Status;
                _refusal = string.IsNullOrWhiteSpace(start.Error) ? RefusalText(start.Status) : start.Error;
                return;
            }

            if (start.AttemptId is not { } attemptId)
            {
                _loadError = ExamMessages.LoadFailed;
                return;
            }

            var view = await ExamSitting.GetAsync(attemptId, _disposed.Token);
            if (MockId != mockId)
            {
                return;
            }

            if (view is null)
            {
                _loadError = ExamMessages.LoadFailed;
                return;
            }

            Apply(view);
        }
        catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Loading mock {MockId} for sitting failed", mockId);
            if (MockId == mockId)
            {
                _loadError = ExamMessages.LoadFailed;
            }
        }
    }

    private async Task RetryAsync()
    {
        var mockId = MockId;
        Reset();
        _focus = FocusTarget.Heading;
        await LoadAsync(mockId);
    }

    /// <summary>Shows a fresh view from the server; keeps the current question when it still exists.</summary>
    private void Apply(AttemptView view)
    {
        _view = view;
        _attemptId = view.AttemptId;
        _index = Math.Clamp(_index, 0, Math.Max(0, view.Questions.Count - 1));
        _confirming = false;
        _shown.Clear();
        _saved.Clear();
        foreach (var question in view.Questions)
        {
            _shown[question.Number] = question.SelectedOptionIndex;
            _saved[question.Number] = question.SelectedOptionIndex;
        }

    }

    private int? Selected(int number) => _shown.TryGetValue(number, out var selected) ? selected : null;

    private async Task SelectAsync(int number, int option)
    {
        if (_view is not { Submitted: false } || _submitting || _attemptId is not { } attemptId)
        {
            return;
        }

        // Show the choice straight away; it's reverted below if the save fails. An open confirm panel's count is now
        // stale, so close it; Submit counts again.
        _saveError = null;
        _confirming = false;
        _shown[number] = option;
        var stamp = ++_saveStamp;
        _latestSave[number] = stamp;

        var save = SaveInOrderAsync(_saveTail, attemptId, number, option);
        _saveTail = save;
        var outcome = await save;

        if (_attemptId != attemptId || _disposed.IsCancellationRequested)
        {
            return;
        }

        // A locked reload that failed cleared the view; nothing is left to update.
        if (_view is null)
        {
            return;
        }

        switch (outcome)
        {
            case SaveAnswerOutcome.Saved:
                _saved[number] = option;
                break;
            case SaveAnswerOutcome.Locked:
                // An earlier queued save already reloaded the locked attempt, or is still reloading it; reload and
                // announce once.
                if (_lockedReload || _view is { Submitted: true })
                {
                    return;
                }

                _lockedReload = true;
                await ReloadLockedAsync(attemptId);
                break;
            default:
                // Only the newest save for this question decides what it shows; an older one was overtaken.
                if (_latestSave.TryGetValue(number, out var latest) && latest == stamp)
                {
                    _shown[number] = _saved.GetValueOrDefault(number);
                    // Name the question when the user has since moved to another one.
                    var position = _view.Questions.ToList().FindIndex(q => q.Number == number);
                    _saveError = position == _index || position < 0
                        ? ExamMessages.SaveFailed
                        : $"Question {position + 1}: {ExamMessages.SaveFailed}";
                }

                break;
        }
    }

    /// <summary>Waits for the previous save, then saves. Null when the save threw.</summary>
    private async Task<SaveAnswerOutcome?> SaveInOrderAsync(Task previous, Guid attemptId, int number, int? option)
    {
        await previous;

        // Always finish asynchronously, so the optimistic choice renders before any revert and the browser's own
        // tick on the radio is overwritten by a real diff.
        await Task.Yield();
        try
        {
            // Not the dispose token: save-as-you-go mustn't drop a chosen answer when the user navigates away.
            return await ExamSitting.SaveAnswerAsync(attemptId, number, option, CancellationToken.None);
        }
        catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Saving an answer failed");
            return null;
        }
    }

    /// <summary>The attempt was submitted elsewhere (another tab): show it as the server has it.</summary>
    private async Task ReloadLockedAsync(Guid attemptId)
    {
        try
        {
            var view = await ExamSitting.GetAsync(attemptId, _disposed.Token);
            if (_attemptId != attemptId)
            {
                return;
            }

            if (view is null)
            {
                _view = null;
                _loadError = ExamMessages.LoadFailed;
            }
            else
            {
                Apply(view);
                _lockedNotice = view.Submitted;
            }
        }
        catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Reloading a locked attempt failed");
            _view = null;
            _loadError = ExamMessages.LoadFailed;
        }

        _focus = FocusTarget.Heading;
        Announce(ExamMessages.Locked);
    }

    private void Previous() => MoveTo(_index - 1);

    private void Next() => MoveTo(_index + 1);

    private void MoveTo(int index)
    {
        if (_view is null || index < 0 || index >= _view.Questions.Count)
        {
            return;
        }

        _index = index;
        _saveError = null;
        // The heading names the new question; focus there so Previous or Next turning disabled can't drop it to <body>.
        _focus = FocusTarget.Heading;
    }

    private async Task RequestSubmitAsync()
    {
        if (_view is not { Submitted: false } || _submitting || _preparing || _confirming)
        {
            return;
        }

        _submitError = null;
        // Let pending saves land (or revert) first, so the count matches what the server will mark. Busy meanwhile,
        // so Submit doesn't look dead on a slow connection.
        _preparing = true;
        try
        {
            // A save started while waiting extends the tail, so wait until it stops moving.
            Task tail;
            do
            {
                tail = _saveTail;
                await tail;
            }
            while (tail != _saveTail);
        }
        finally
        {
            _preparing = false;
        }

        if (_view is not { Submitted: false })
        {
            return;
        }

        var unanswered = _view.Questions.Count(q => _saved.GetValueOrDefault(q.Number) is null);
        if (unanswered > 0)
        {
            _confirmCount = unanswered;
            _confirming = true;
            _focus = FocusTarget.ConfirmText;
            return;
        }

        await SubmitAsync();
    }

    private void CancelConfirm()
    {
        _confirming = false;
        _focus = FocusTarget.SubmitButton;
    }

    private async Task SubmitAsync()
    {
        // Set before any await, so a second click can't submit twice.
        if (_submitting || _attemptId is not { } attemptId || _view is not { Submitted: false })
        {
            return;
        }

        _submitting = true;
        _submitError = null;
        try
        {
            await _saveTail;
            var score = await ExamSitting.SubmitAsync(attemptId, _disposed.Token);
            if (_attemptId != attemptId)
            {
                return;
            }

            if (score is null)
            {
                _submitError = ExamMessages.AttemptNotFound;
                return;
            }

            _view = _view with { Submitted = true, Score = score };
            _confirming = false;
            _focus = FocusTarget.Heading;
            Announce(ScoreText(score));
        }
        catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Submitting attempt {AttemptId} failed", attemptId);
            _submitError = ExamMessages.SubmitFailed;
        }
        finally
        {
            _submitting = false;
        }
    }

    /// <summary>Sets the live region's text so that it is always read out, even when it repeats the last message.</summary>
    private void Announce(string text)
    {
        _announceWithSuffix = !_announceWithSuffix;
        _announcement = _announceWithSuffix ? text + NoBreakSpace : text;
    }

    private static string ScoreText(AttemptScore score) => $"You scored {score.Correct} / {score.Total} ({score.Percent}%)";

    private static string RefusalText(StartAttemptStatus status) => status switch
    {
        StartAttemptStatus.MockNotFound => ExamMessages.MockNotFound,
        StartAttemptStatus.StillGenerating => ExamMessages.StillGenerating,
        StartAttemptStatus.NoQuestions => ExamMessages.NoQuestions,
        _ => ExamMessages.LoadFailed,
    };

    public void Dispose() => _disposed.Cancel();
}
