# E5 build log: Results and source review (9 Dec 2026)

Branch `feat/e5-review`, from `dev` at `9fe0a2d`.

## Decisions
| When | Decision | Why |
|---|---|---|
| Start | **No migration.** E3 already stored `MockQuestionSource` with no foreign key to `Passages`, and E4 stored the answers | Review is a read over existing data (D2) |
| Start | **`IAttemptReview.GetAsync` refuses an unsubmitted attempt** (`NotSubmitted`) before reading any correct answer or explanation | E4 kept answers off the wire before submit; the review DTO must not undo that |
| Start | **Routes:** `/results` (list) and `/results/{AttemptId:guid}` (review). Source links go to the existing `/sources/{PassageId}` (S2.2.3) | One place for each view |
| Start | **Shared wording, excerpt length (160), date format (UTC, culture-free) and hrefs live in `ReviewText`**, in the contracts commit | Two agents had to agree on them (the E4 retrospective rule) |
| Start | **Sources for an attempt load in one projected query** (`Id`, document name, page, text); passage entities, with their 1024-dimension vectors, are never materialised | Speed, and a missing passage simply drops out of the join and shows "source removed" (D4, S5.1.2 AC3) |
| Agent | Excerpts cut at a word boundary, unless the only space falls before half the limit; then a hard cut | Avoids a near-empty excerpt (pinned by a unit test) |
| Agent | "Backed by N sources" counts removed sources too; a question with no sources shows no block | The count matches what the student sees listed |

## Plan and orchestration
- **Main session (opus):** orientation, an advisor check, and the contracts commit `22924f2`: `IAttemptReview` and its DTOs, `ReviewText`, and a registered stub `AttemptReviewService`, so the UI branch's host tests resolve the service.
- **Two agents in parallel,** each in a worktree created by hand at `22924f2`, with a HEAD check first:

| Agent | Branch | Model, effort | Scope | Tool calls | Tokens |
|---|---|---|---|---|---|
| dotnet-developer | `feat/e5-service` | opus medium | `AttemptReviewService`, `ReviewExcerpt`, unit and integration tests, the no-AI host test | 33 | 104k |
| ui-developer | `feat/e5-ui` | opus medium | `Results`, `AttemptResult`, the sitting page's results link, bUnit tests, `AppShellTests` | 45 | 108k |

- Tokens only, from Claude Code's subagent totals. Both stayed under the 50-call guide, and their branches merged with no conflicts.
- After the merge, the main session tightened the no-AI host test to require 200 from `/results/{id}`; the service branch had accepted 404 because the page didn't exist there.

## What was built
- **`AttemptReviewService`:** `ListAsync` returns submitted attempts only, newest first. `GetAsync` reads in three steps: the attempt state (refusing NotFound and NotSubmitted), the questions with selections and passage IDs, then one projected source query. Sources are ordered by document name (ordinal), page and ID, with removed sources last.
- **`/results`:** past attempts with date and score, newest first, each linking to its review. It has an empty state and an error state with a retry.
- **`/results/{id}`:**
  - **Score:** shown as a number and a percentage.
  - **Questions:** each is a native `<details>` with ✔/✘ and a screen-reader text equivalent. Expanding one shows your answer (or "Not answered"), the correct answer, and the explanation. When the two answers differ, the correct one is marked by a border and bold text, so the difference doesn't rely on colour alone.
  - **Sources:** listed under "Backed by N sources". Each links to the passage view and shows the document name, page and excerpt. A missing passage shows "source removed" with no link.
- **Sitting page:** after submit, it links to the attempt's results.
- All stored text renders as plain text (no `MarkupString`).

## Verification
Counts are from local runs: CI has no .NET build or test job until E6.

| Check | Result |
|---|---|
| `dotnet build ProMoq.slnx` (merged) | 0 warnings, 0 errors |
| Unit tests (merged) | 480/480 pass |
| Integration tests (merged, Testcontainers) | 117/117 pass |
| No AI (D2) | The strict-mock host test runs `GetAsync` before submit (NotSubmitted), `ListAsync` and `GetAsync` after it, and GETs `/results/{id}` (200). `VerifyNoOtherCalls()` passes on both providers |
| Compose | `docker compose up --build` on port 8090 (8080 was taken by another project): healthy, `/results` serves 200 |
| 360px layout | Not checked in a browser yet (see the PR) |

### AC → test map
| AC | Tests |
|---|---|
| S5.1.1 AC1 score as number and %, each question ✔/✘ | `AttemptResultPageTests` (S5_1_1_AC1_*); `AttemptReviewTests` correct, wrong and unanswered |
| S5.1.1 AC2 expand: my answer, correct answer styled when different, explanation | `AttemptResultPageTests` (S5_1_1_AC2_*, including unanswered) |
| S5.1.1 AC3 past attempts, date and score, newest first | `ResultsPageTests`; `AttemptReviewTests` list order and submitted-only |
| S5.1.2 AC1 one source: name, page, excerpt, link to the passage view | `AttemptResultPageTests` (S5_1_2_AC1_*); `AttemptReviewTests` one source; `ReviewExcerptTests` |
| S5.1.2 AC2 two documents → both linked, "Backed by 2 sources" | `AttemptResultPageTests` (S5_1_2_AC2_*); `AttemptReviewTests` two documents and source order |
| S5.1.2 AC3 missing passage → "source removed", the rest works | `AttemptResultPageTests` (S5_1_2_AC3_*); `AttemptReviewTests` deleted passage |
| D6 untrusted text | `AttemptResultPageTests` hostile text rendered escaped; `AttemptReviewTests` hostile name and text round-trip |
