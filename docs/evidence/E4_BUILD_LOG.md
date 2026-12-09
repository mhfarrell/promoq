# E4 build log: Taking the exam (9 Dec 2026)

Branch `feat/e4-take-exam`, from `dev` at `e31b44a`.

## Decisions
| When | Decision | Why |
|---|---|---|
| Start | **S4.1.1 was already built in E3** (`/mocks/new`: 5–20 questions, Generate disabled with a Library link). E4 builds S4.1.2 and S4.1.3 | `NewMockPageTests` already covers S4.1.1 AC1 and AC2 |
| Start | **One attempt per mock** (unique index on `Attempts.MockId`). Opening a mock again resumes its attempt; after submit it shows the score. Matt can overrule this if he wants resits | It's the simplest model, and the unique index makes start-or-resume idempotent when the prerender and interactive renders both start the attempt |
| Start | **The sitting route is `/mocks/{MockId:guid}`** | E3's "Start mock" already links there, and the `guid` constraint can't collide with `/mocks/new` |
| Start | **After submit, the page shows a locked score** ("You scored X / N (P%)") with no correct answers or explanations | `/results/{id}` and the per-question review are E5 |
| Start | **The sitting DTO carries no correct index or explanation** | They're never sent to the page before submit |
| Start | **The lock is held in the database.** Save and submit both take `SELECT … FOR UPDATE` on the attempt row. Submit marks only stored answers and stamps `SubmittedAt` once | No save can land after submit, and a double submit returns the same score (S4.1.3 AC2, AC3) |
| Start | Options are never reshuffled when sat | `CorrectOptionIndex` refers to the stored order (S3.2.3 AC5 shuffles once, at generation) |

## Plan and orchestration
- **Main session (opus):** orientation, an advisor check, and the contracts commit `9a7bc0a`. It added the `Attempt` and `AttemptAnswer` entities, one migration (`AddAttempts`), `IExamSitting` with its DTOs, `ExamMessages`, and an empty `AddExamSitting()` already called from `Program.cs`. That empty registration avoids E3's `Program.cs` conflict.
- **Two agents in parallel,** each in a worktree created by hand at `9a7bc0a`, with a HEAD check first:

| Agent | Branch | Model, effort | Why | Scope | Tool calls | Tokens |
|---|---|---|---|---|---|---|
| dotnet-developer | `feat/e4-sitting` | opus xhigh | Row locks, idempotent create, submit races | `ExamSitting`, `AttemptMarker`, unit and integration tests, the no-AI test | 59 | 150k |
| ui-developer | `feat/e4-ui` | opus medium | One page | `Sitting.razor(.cs)`, bUnit tests | 33 | 109k |

- Tokens only, from Claude Code's subagent totals (the same measure as `E2_BUILD_LOG.md`).
- Both stayed within the 50-call guide or close to it. Their branches merged with no conflicts.

## What was built
- **`ExamSitting`** takes only `IDbContextFactory<AppDbContext>` and `TimeProvider`.
  - **Start:** reads the mock's status and question count, then inserts the attempt. If a concurrent start wins the race, it catches the unique violation and reads back the winner's attempt.
  - **Save:** in a transaction with the attempt row locked, it refuses an unknown attempt, then a submitted one (Locked), a question not in this mock, and an option index outside 0–3. It then upserts the answer, or deletes it when the selection is null.
  - **Submit:** in a transaction with the attempt row locked, it marks the stored answers with `AttemptMarker` (unanswered is wrong) and sets `SubmittedAt` and `CorrectCount`. Submitting again returns the stored score unchanged.
- **The `/mocks/{MockId}` page:**
  - Shows one question at a time: a "Question n of N" counter, the stem as a `<legend>` with native radios, and Previous/Next.
  - Saves each selection as it's made. Saves run in order; a failed save reverts the selection and shows an alert, and `Locked` reloads the page.
  - Submit waits for pending saves, then shows an inline confirm with the unanswered count ("Submit anyway" / "Keep answering"; no browser dialog). After submit it shows the locked score.
  - Refusals (unknown mock, still generating, no questions) show fixed text and a link to New mock. Question text renders only as plain text.
- **S3.2.4 AC2 is now complete:** "Start mock" leads to a working sitting page.

## Verification
Counts are from local runs: CI has no .NET build or test job until E6.

| Check | Result |
|---|---|
| `dotnet build ProMoq.slnx` (merged) | 0 warnings, 0 errors |
| Unit tests (merged; `dotnet test tests/ProMoq.UnitTests`) | 443/443 pass before the review fixes; 452/452 after them (`af9ceb0`) |
| Integration tests (merged; `dotnet test tests/ProMoq.IntegrationTests`, Testcontainers) | 109/109 pass, before and after the review fixes |
| S4.1.2 AC3, no AI | A host with Strict `Mock<IQuestionGenerator>` and `Mock<IEmbeddingProvider>` runs start, get, save and submit, and GETs every page, including `/mocks/{id}` before and after submit (200, score shown). `VerifyNoOtherCalls()` passes on both |
| Concurrency | 8 parallel starts produce one attempt. 6 concurrent submits give one score and one `SubmittedAt`. A save blocked on the row lock returns Locked once a submit commits. Five rounds of 6 saves racing a submit: the stored score always matches the saves that succeeded |

### AC → test map
| AC | Tests |
|---|---|
| S4.1.1 AC1, AC2 set up a mock (built in E3) | `NewMockPageTests`: `S411_AC1_CountBounds`, `S411_OutOfRangeNotStarted`, `S411_AC2_ZeroDisablesGenerate`. The 4-option format is enforced at generation (`QuestionValidator`) and shown on the sitting page |
| S4.1.2 AC1 one question, counter, next/previous | `SittingPageTests` (S4_1_2_AC1_*) |
| S4.1.2 AC2 selection kept, saved as you go | `SittingPageTests` (S4_1_2_AC2_*); `ExamSittingTests` save, replace and clear |
| S4.1.2 AC3 no AI calls | `ExamSittingTests` no-AI host test; `AttemptMarkerTests` (DI resolves without `AddAiProviders`) |
| S4.1.3 AC1 unanswered count and confirm | `SittingPageTests` (S4_1_3_AC1_*, plus `S4_1_3_SubmitDrainsSaves` for pending saves) |
| S4.1.3 AC2 compare with the stored option, unanswered wrong, locked | `AttemptMarkerTests`; `ExamSittingTests` submit and lock tests; `SittingPageTests` (S4_1_3_AC2_*) |
| S4.1.3 AC3 same answers give the same score | `AttemptMarkerTests` marks twice; `ExamSittingTests` resubmit and concurrent submit |

## Compose smoke (after the review fixes, `af9ceb0`, Fake providers)
- **Upgrade path:** `docker compose -p promoq-e3 up --build` (`WEB_PORT=8090`) on the existing E3 database volume. `AddAttempts` applied at startup on top of the E3 migrations and data. The log line `libgssapi_krb5.so.2` is Npgsql probing for Kerberos in the Linux image; it existed before E4 and is harmless.
- **F1a:** the prerendered HTML of `/mocks/{id}` has `<fieldset … disabled>`.
- **Flow in Chrome:**
  1. New mock showed "Up to 12 questions possible". Generating 5 went to "5 / 5 ready", and Start mock opened `/mocks/{id}`.
  2. "Question 1 of 5" showed. Option A was picked, then changed to B; after a reload, B was still selected.
  3. Submit showed "You have 4 unanswered questions…". "Submit anyway" gave "You scored 1 / 5 (20%)", which is correct: only Q1 was answered, and it was right.
  4. After a reload the page opened straight into the locked score.
  5. A first smoke before the fixes (a seeded mock with an HTML-like stem) showed the stem as plain text and scored 0 / 3, as expected.
- **360 px:** the page was loaded in a same-origin iframe 360 px wide (client width 356 after the scrollbar). `scrollWidth` 356 means no horizontal scroll. The stem wraps to two lines, and the options end at 340 px, which leaves the 16 px gutter. Headless Chrome's `--window-size=360` screenshots looked clipped, but that is because headless lays out at its minimum width, about 500 px, and crops. The same false clipping showed on the unchanged New mock page.

## Known limits, accepted or carried forward
- **No resits.** There's one attempt per mock; a resit means generating a new mock.
- **A lost start race logs an error-level EF line** for the caught unique violation. It's harmless; `INSERT … ON CONFLICT DO NOTHING` would silence it.
- **Carried forward from E3, not needed by any E4 AC:** RC2 (a run cut short ends Ready without saying it stopped early), the F6 rider, F8 (no cap on queued mocks) and the live Claude smoke test, which needs Matt's key.
- **F1b (deferred, low):** the sitting page flashes "Loading your mock…" and loads twice per visit (prerender, then interactive), the same as Library and NewMock. Follow-up: persisted component state on all three pages.
- **C4 (deferred, low):** with two tabs on one sitting, the unanswered count comes from this tab's saves. Marking always uses the server's rows.
- **C5 (rejected as a defect, product call for Matt):** one attempt per mock, and a one-click submit when nothing is unanswered (S4.1.3 AC1), make a misclicked Submit final. A resit means generating a new mock.

## Review
See `docs/evidence/reviews/2026-12-09-pr17-e4-take-exam.md`.
- **Deep review:** 6 first-pass reviewers, then the senior contrarian, then the team lead. 16 findings plus C1–C5. Verdict: **approve with fixes**.
- **Accepted mediums:**
  - Changing behaviour: F1a (radios disabled until the page is interactive) and F2 (Submit drains pending saves before counting; F4 and F7 were duplicates of F2).
  - Test gaps that don't change behaviour: F8, F9 and F13.
- **Accepted lows:** F3, F5, F6, F10–F12, F14–F16, C1, C2 and C3.
- **Deferred:** F1b and C4. **Rejected:** C5.
- **Re-check** of the fix commits (`7724527..dc7bffb`, 281 lines; one round). Three fresh area reviewers ran: `ui-developer`, `tester` and `fullstack-developer`. Nothing was critical, high or a medium that changes behaviour, so there was no escalation and no further round.
  - **Fixed** at `2c8c166` (unit 453/453, integration 109/109):
    - ui-1: a Locked result while a reload is still running no longer starts a second reload.
    - tester-1, tester-2 and tester-3 (mediums with no behaviour change): the order and once-only assertions are now deterministic, using held tasks. The radios are asserted enabled once the page is interactive. Each test was checked by reverting its fix: 5 of 35 page tests failed, then the fix was restored.
    - Docs lows: the stale counts and the finding lists.
  - **Accepted residual, ui-2 (low):** because saves outlive the page (C2), reopening the same mock at once can load before a late save lands. That question then shows unanswered until the page reloads. Marking still uses the server's rows.
