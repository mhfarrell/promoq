# Deep review: PR #29, delete a document (S2.3.1, D4 reversed)

- **Target:** `git diff origin/dev...origin/feat/document-deletion` at `4a62496`
- **Size:** 11 files, 921 lines added and 26 deleted
  - UI: 159
  - .NET: 225
  - tests: 566

## Reviewers

| Pass | Agent | Model / effort | Count | Scope |
|---|---|---|---|---|
| 1 | ui-developer | opus, agent default | 1 | `Library.razor(.cs)` |
| 1 | dotnet-developer | opus, agent default | 1 | `src/ProMoq.Web/Documents/` |
| 1 | fullstack-developer | opus, agent default | 1 | end to end against S2.3.1 and D4 |
| 1 | tester | opus, agent default | 1 | the whole change against its tests |
| 2 | senior-contrarian | opus xhigh | 1 | F1–F8, plus misses |
| 3 | team-lead | opus xhigh | 1 | final rulings |

## First-pass findings

| # | Reviewer | Severity | Finding |
|---|---|---|---|
| F1 | ui | medium | Re-entrancy guard and dismiss path are untested |
| F2 | ui | low | An in-flight poll can bring the deleted row back |
| F3 | ui | low | No busy state while a delete runs; other Delete clicks are silently dropped |
| F4 | dotnet | low | Exceptions from CancelRunAsync escape DeleteAsync after the row is deleted |
| F5 | tester | medium | No test for the in-flight delete guard |
| F6 | tester | low | Escape/outside-click close and the "reload fails after delete" path are untested |
| F7 | tester | low | Wall-clock bound in Rate_wait_cancelled adds flake risk |
| F8 | tester | low | FailAsync lock-order change and its "row already gone" branch have no test |

The fullstack reviewer reported no findings: the conditional delete, cascade, per-run cancellation, row locking and "source removed" all held end to end.

## Contrarian points that changed the outcome
- **F1 and F5 downgraded to low:** losing the guards gives a confusing message, not lost data, because the conditional delete returns AlreadyDeleted.
- **F4:** a hunch. The app registers no cancellation callbacks.
- **F8:** the proposed test can't detect the regression.
- **C1–C6 added:**
  - C1: a mock generating during a delete
  - C2: no browser test of the dialog
  - C3: keep the dialog open during the delete
  - C4: Warning log on a user delete
  - C5: concrete dependency
  - C6: stale HANDOFF item

## Orchestrator's browser check (Compose with Fake providers, Chrome, 10 Dec 2026)
This addresses C2.

| Check | Result |
|---|---|
| Dialog opens | Shows the name as plain text, the right message, and focus on Cancel (`data-testid=cancel-delete`) |
| Escape | Closes the dialog, deletes nothing, and returns focus to the row's "Delete plexus-notes.pdf" button |
| Confirm | Deletes the document, refreshes the list, shows the visible outcome "Deleted plexus-notes.pdf.", and puts focus on the "Your documents" h2 (Fluent's focus restore didn't take it back) |
| 360px, long unbroken name | `scrollWidth` 356 equals `clientWidth` 356 |

**Found:** after the delete, the sr-only status announcer still read "…plexus-notes.pdf: Ready." It isn't refreshed after a delete. This is added to the fix list as a low.

## Team lead's output (verbatim)

PR #29 deep review, final pass (team lead, xhigh). Target: origin/dev...origin/feat/document-deletion at 4a62496 (11 files, +921/-26).

I checked the disputed points myself, in the PR code and in the Fluent UI 5.1.0 package (`~/.nuget/packages/microsoft.fluentui.aspnetcore.components/5.1.0`). The backend concurrency design holds as both the .NET and full-stack reviewers said. Every finding left is low.

### Rulings: first-pass findings

- **F1 (ui-1), guard half: reject.** It duplicates F5 and is ruled there.
- **F1 (ui-1), dismiss half: reject.** It duplicates F6(a), ruled below. The contrarian is right that the `!_deleting` check at Library.razor.cs:101 is dead, because `doc` is captured at :110 and the `finally` at :138 nulls `_pendingDelete` anyway.
- **F2 (ui-2): defer.** The bug is real but the window is narrow. The contrarian's correction holds: the row stays visible for one more round trip rather than disappearing and coming back, because there is no render between :151 and the gate wait. It fixes itself on the next poll. Log it as a follow-up (see item 6).
- **F3 (ui-3): accept (low), with the minimal fix only.** Today a slow delete shows no progress, and ignored row clicks look broken. Fix it with one status line in the existing `delete-outcome` region (item 1). This is not C3's restructure.
- **F4 (dotnet-1): reject.** The app registers no cancellation callbacks (`.Register(` isn't used under src). The framework and Npgsql callbacks don't throw. If it ever happened, the UI maps it to Failed, and the next poll removes the row. A speculative catch-all would only hide bugs.
- **F5 (tester-1): accept, downgraded to low (changes behaviour: no).**
  - Without the :80 guard the result is a confusing, emptied dialog, not lost data. The conditional delete makes a duplicate delete return AlreadyDeleted.
  - Test only the :80 row guard, with a TaskCompletionSource (item 2).
  - Don't test the :110 confirm guard. It sits behind a hidden dialog and a Disabled button, and reaching it in bUnit needs JS-interop plumbing.
- **F6(a) (tester-2): reject.** The `OnStateChange` handler is state hygiene only:
  - If Escape left `_pendingDelete` set, the next `AskDeleteAsync` overwrites it.
  - Confirm can't be reached while the dialog is closed. The proposed test clicks confirm on a closed dialog, which only bUnit can do.
- **F6(b) (tester-2): accept (low).** The local drop at :151 is the only thing that keeps a deleted row off screen when the reload fails. Pin it with a test (item 3).
- **F7 (tester-3): accept (low).** The `HoldingTimeProvider` timer never fires unless released, so `WaitUntilDoneAsync` already fails without the fix. The 15 s stopwatch adds only flake risk (item 4).
- **F8 (tester-4): reject.**
  - The proposed test can't detect the regression it targets: the old `FailAsync` never recreated a row either.
  - The lock order can't be tested deterministically, and the comment at DocumentProcessor.cs:233 is the right safeguard.

### Rulings: contrarian's findings

- **C1: defer.** The path exists, and its outcome is consistent with D4: questions saved during the delete show "source removed", with no errors. Two consequences go to Matt as a known limitation (item 6), with the optional follow-up "`SavePassedAsync` rejects a question whose cited passages are all gone":
  - the mock can end Failed with the generic NoneGenerated text
  - it can end Ready with sources that are already gone
- **C2: defer.**
  - Only one of the four claims could fail destructively: Cancel's autofocus. The source covers it: the v5 bundle's fluent-dialog `show()` runs `this.querySelector("[autofocus]")?.focus?.()` straight after `showModal()`, `FluentButton` has an `Autofocus` parameter, and LibraryPageTests.cs:452 pins the attribute.
  - The other three claims fail harmlessly.
  - Its home is the HANDOFF follow-up line in item 6, not a vague "later E2E": S6.2.3's AC doesn't mention the dialog, and there's no E2E project yet.
- **C3: reject.**
  - The fluent-dialog `clickHandler` hides a modal on a click outside (`e.target===this.dialog`; only `type=alert` is exempt). `PreventDismissOnEscape` doesn't stop that.
  - Keeping the dialog open mid-delete therefore wouldn't make the page inert. The :80 guard is still needed, and the claimed simplification goes away while new mid-delete dialog states appear.
  - F3's one-line status covers the user-visible gap.
- **C4: reject.** Message 2006 names both causes, and 2202 at Information tells them apart. Splitting the cause in the processor would mean passing the shutdown token separately, which isn't worth it.
- **C5: reject.** There is one implementation in one project. An interface just for test construction is YAGNI.
- **C6: accept.** HANDOFF.md item 3 still lists deletion as next work. It should change in this PR, since the merge is what makes it done (item 5).
- **Hunches: reject all three.**
  - The interface wording on temp-file removal is accurate in effect: the run removes the file moments later.
  - Running more than one replica is out of scope: the queue is in-memory, so the app already assumes a single instance.
  - Two polite live regions updating in one render is speculative.

### Verdict: approve with fixes

Nothing critical, high or behaviour-changing medium. F5 was labelled medium by the tester; I've ruled it low, and either way its "changes behaviour" field is no.

**Process (I'm overruling the contrarian's "no further round"):** CLAUDE.md's merge rule says the fixes need their one re-check.
- The fixes are well under 600 lines, so the re-check is a fresh `ui-developer` (Library.razor.cs, LibraryPageTests.cs) and a fresh `tester` (LibraryPageTests.cs, DocumentDeletionTests.cs), run in parallel and scoped to the fix commits.
- There's no contrarian or team-lead pass unless one of them reports a critical, high or behaviour-changing medium.
- Suggested routing for the fixes: one `ui-developer` (opus medium) for items 1–5. They're small and coupled, because the F5 test asserts the F3 status line.

### Ordered fix list

1. **F3**, in `src/ProMoq.Web/Components/Pages/Library.razor.cs`, `ConfirmDeleteAsync`:
   - Call `AnnounceDelete($"Deleting {doc.Name}…")` (U+2026, like "Uploading…") right after `_deleting = true;`, before `await _deleteDialog.HideAsync()`.
   - It must be set **before the first await**, because Blazor renders a handler only at its first yield and when it completes. A status set after HideAsync never shows in a real browser, but would still pass in bUnit.
   - Keep the row Delete buttons enabled; focus returns to them.
2. **F5**, in `tests/ProMoq.UnitTests/LibraryPageTests.cs`. Test name under 32 characters.
   - Hold `DeleteAsync(a.Id, …)` on a `TaskCompletionSource<DocumentDeleteResult>`.
   - Open a.pdf's dialog and confirm.
   - Assert that `delete-outcome` reads "Deleting a.pdf…" (trim the U+00A0 suffix).
   - Click b.pdf's row Delete. Assert that `delete-name` isn't "b.pdf", and that `DeleteAsync` ran once for a.Id and never for b.Id.
   - Release the TCS with Deleted. Assert "Deleted a.pdf.", a.pdf gone and b.pdf listed.
   - Mutation check: the test must fail with `_deleting ||` removed from line 80.
3. **F6(b)**, same file:
   - The first `ListAsync` returns a.pdf and b.pdf, `DeleteAsync(a)` returns Deleted, and the second `ListAsync` throws.
   - Assert a.pdf is gone, b.pdf is shown, `load-error` is shown and `delete-outcome` reads "Deleted a.pdf.".
   - Mutation check: the test must fail with line 151's local filter removed.
4. **F7**, in `tests/ProMoq.IntegrationTests/DocumentDeletionTests.cs`, `S2_3_1_AC2_Rate_wait_cancelled`: remove the `Stopwatch` variable and the `BeLessThan(15 s)` assertion, plus the `System.Diagnostics` using if nothing else needs it.
5. **C6**, in `docs/spec/HANDOFF.md`: replace item 3 with "Document deletion: done in PR #29", plus the follow-up line from item 6.
6. **Record the deferrals** in the PR description and in that HANDOFF line:
   - F2: a poll that started before the delete can keep the deleted row for one more refresh.
   - C1: deleting a document while a mock generates is accepted under D4. Ask Matt whether to accept it as is or add the `SavePassedAsync` check.
   - C2: a real-browser check of the delete dialog's keyboard path: Cancel focused on open, Escape deletes nothing, focus returns. Add it to S6.2.3 when the E2E project lands.
   - Also list in the PR the rejected findings and the F5 downgrade (medium to low), each with its one-line reason.

## Added by the orchestrator's browser check
7. **[low]** The sr-only status announcer in `Library.razor(.cs)` still lists a deleted document as "Ready". After a delete, remove the deleted document from the announcer's text, or rebuild that text from the refreshed list. Add a bUnit test.

## Outcome
- **Fix list (items 1–5 and 7):** applied in `724d7af..ff6096a` by a ui-developer (opus medium).
  - Unit tests: 628 passed. `DocumentDeletionTests`: 8 passed.
  - Three mutation checks each failed only on their own guarded line.
- **One re-check** of the fix commit, by a fresh ui-developer (verdict: approve) and a fresh tester (verdict: approve with fixes). They raised two lows, both test-only, and fixed in the next commit with no further round:
  - `Times.Never` on b's delete couldn't fail. Dropped; the `delete-name` assertion is the guard check.
  - The announcer check was negative-only. It now asserts the announcer is empty after the delete.
- **Deferred, recorded in `HANDOFF.md` item 3:**
  - F2: a stale poll can show the deleted row for one more refresh.
  - C1: deleting during generation. Accepted as a known limitation (Matt, 10 Dec 2026).
  - C2: dialog keyboard path in the E2E test.
