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
| Check | Result |
|---|---|
| `dotnet build ProMoq.slnx` (merged) | 0 warnings, 0 errors |
| Unit tests (merged; `dotnet test tests/ProMoq.UnitTests`) | 443/443 pass |
| Integration tests (merged; `dotnet test tests/ProMoq.IntegrationTests`, Testcontainers) | 109/109 pass |
| S4.1.2 AC3, no AI | A host with Strict `Mock<IQuestionGenerator>` and `Mock<IEmbeddingProvider>` runs start, get, save and submit, and GETs every page, including `/mocks/{id}` before and after submit (200, score shown). `VerifyNoOtherCalls()` passes on both |
| Concurrency | 8 parallel starts produce one attempt. 6 concurrent submits give one score and one `SubmittedAt`. A save blocked on the row lock returns Locked once a submit commits. Five rounds of 6 saves racing a submit: the stored score always matches the saves that succeeded |

### AC → test map
| AC | Tests |
|---|---|
| S4.1.2 AC1 one question, counter, next/previous | `SittingPageTests` (S4_1_2_AC1_*) |
| S4.1.2 AC2 selection kept, saved as you go | `SittingPageTests` (S4_1_2_AC2_*); `ExamSittingTests` save, replace and clear |
| S4.1.2 AC3 no AI calls | `ExamSittingTests` no-AI host test; `AttemptMarkerTests` (DI resolves without `AddAiProviders`) |
| S4.1.3 AC1 unanswered count and confirm | `SittingPageTests` (S4_1_3_AC1_*) |
| S4.1.3 AC2 compare with the stored option, unanswered wrong, locked | `AttemptMarkerTests`; `ExamSittingTests` submit and lock tests; `SittingPageTests` (S4_1_3_AC2_*) |
| S4.1.3 AC3 same answers give the same score | `AttemptMarkerTests` marks twice; `ExamSittingTests` resubmit and concurrent submit |

## Known limits, accepted or carried forward
- **No resits.** There's one attempt per mock; a resit means generating a new mock.
- **A lost start race logs an error-level EF line** for the caught unique violation. It's harmless; `INSERT … ON CONFLICT DO NOTHING` would silence it.
- **Carried forward from E3, not needed by any E4 AC:** RC2 (a run cut short ends Ready without saying it stopped early), the F6 rider, F8 (no cap on queued mocks) and the live Claude smoke test, which needs Matt's key.
- **Not yet checked in a real browser** at 360 px width (bUnit only), until the Compose smoke below.

## Review
To follow on the PR.
