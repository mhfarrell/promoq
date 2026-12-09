# Deep review: PR #7, Epic E1 Foundations (9 Dec 2026)

**Target:** PR #7, `feat/e1-foundations` into `dev`, diffed with `git diff origin/dev...feat/e1-foundations` at `522b2eb`.
**Size:** 68 files, +3,806 / −5 lines. That includes a 14 MB PDF, `package-lock.json` and the EF migration designer.
**Purpose:** Epic E1 (S1.1.1, S1.1.2, S1.2.1) of `docs/spec/BACKLOG.md`.

## Reviewers

All reviewers were fresh agents with no access to the author's context. Briefs held only the target, the diff command, the slice and the findings format.

| Pass | Agent | Model / effort | Slice | Findings | Tokens |
|---|---|---|---|---|---|
| 1 | ui-developer | opus / medium | `Components/**`, `Styles/`, launchSettings | F26–F30 | 96,961 |
| 1 | dotnet-developer | opus / medium | `Ai/**` | F1–F2 | 70,918 |
| 1 | dotnet-developer | opus / medium | `Data/**`, `Infrastructure/**`, Program, csproj | F9–F13 | 74,275 |
| 1 | fullstack-developer | opus / medium | Dockerfile, compose, env, npm, PDF, end to end | F14–F19 | 90,119 |
| 1 | tester | opus / medium | whole change vs S1.1.1 and S1.1.2 ACs (mutation-tested) | F20–F25 | 109,201 |
| 1 | tester | opus / medium | whole change vs S1.2.1 ACs | F3–F8 | 88,183 |
| 2 | senior-contrarian | opus / xhigh | all findings | verdicts + C1–C5 | 205,388 |
| 3 | team-lead | opus / xhigh | final call | verdict + fix list | 122,341 |

## Verdict

**Approve with fixes.** Nothing critical. One high: F26, the page can't scroll once Fluent's base sheet loads.

## Accepted findings (fix before merge), most severe first

| ID | Severity | Finding | Fix (owner) |
|---|---|---|---|
| F26 | high | Fluent 5.1 adopts `default-fuib.css` (`body{height:100dvh;overflow:hidden}`) after the circuit starts, and the layout has no scroll container, so tall pages can't scroll | U1: `h-dvh` shell, `<main>` `overflow-y-auto` (ui) |
| F15 (=F10) | medium | The db healthcheck uses the Unix socket, so it can pass during Postgres init. The app migrates once with no retry, so the first `compose up` can crash | D1: `pg_isready -h localhost` (orchestrator) |
| F3 | medium | Fake embedding determinism is tested only within one process | T5: golden vector (tester) |
| F4 | medium | No test pins "validate before migrate" | T1: unreachable database with a bad dimension throws `AiConfigurationException` (tester) |
| F9 | medium | The `/health/ready` failure path and the live/ready split are untested | T2: dedicated container, stopped (tester) |
| F21 | medium | Recovering the error boundary on navigation is untested (mutation survived) | T3: bUnit `MainLayout` (tester) |
| F22 | medium | The "Try again" click wiring is untested (mutation survived) | T4: click the button (tester) |
| F28 | medium | The Not Found page has no `PageTitle`, and its heading is an `h3` | U3 (ui) |
| F23 (evidence half) | medium | The manual Compose run was recorded only in the PR body | D3: evidence entry (orchestrator) |
| F1 (=F7) | low | The DI "not available" error echoes the provider value | N1 (dotnet) |
| F5, F6, F8, F24 | low | Weak or partial test assertions | T6, T8, T7 (tester) |
| F25 | low | Redundant `ReloadTypesAsync` block | N3: delete it (dotnet) |
| F29 | low | The trace id overflows at 360px | U4: `break-all` (ui) |
| F30 | low | Fluent's unlayered `a` rule overrides the nav utilities | U2: scoped CSS (ui) |
| C2 | low | A config error restart-loops under Compose | D2: `restart: on-failure:3` (orchestrator) |
| C4 | low | The reference shown to users is in no log line | N2: log the trace id, with a test (dotnet) |
| C5 | low | Leftover unlayered template CSS will beat the focus utilities | U5: delete it (ui) |

## Deferred (logged as follow-ups)

| ID | Reason |
|---|---|
| F14, F23 (CI smoke), F13 | Bring S6.2.5 (build, unit, integration, image build) forward to the **next PR, before E2**. Playwright stays in E6 |
| F11 / F20 | Real only for an Accept header with no JSON and no wildcard, and no `/api` endpoint exists yet. Fix with the first story that adds one |
| F12 | Deployment is out of scope. Revisit when hosting is decided |
| F16, F17, F18 | Delivery hygiene PR: pin image tags (including the test factory), password comment, GSS noise |
| F2 | Compose is the only documented run path. Revisit with the inner dev loop |
| C3 | Model-ID format check goes with the real Claude client in E3 |

## Rejected

| ID | Reason |
|---|---|
| F27 | Contrarian: the premise is wrong. The .NET 10 template uses the same global `InteractiveServer` routes. A failing page ends on the boundary's message in place; only the test-only endpoint shows the swap |

## Contrarian disputes that changed the outcome
- **F11:** browsers send `*/*`, so they get ProblemDetails. This, plus no `/api` endpoint existing yet, moved F20 from "accept" to "defer".
- **F27:** the template check removed a proposed change to the render mode.
- **C1** (the PDF can't be kept out of history with a later removal commit) went to Matt.

## Decisions by Matt
- **Gray's Anatomy PDF (F19/C1):** keep it as-is and merge normally. The team lead and contrarian had recommended dropping it or squash-merging (size, 4,324 pages, metadata `/Author`, unverified UK status). **Matt's call.**
- **S1.1.2 AC1 navigation:** keep plain `NavLink` anchors styled with Fluent tokens. `FluentNav` 5.1's roving tabindex fails AC4. AC1 is reworded in `BACKLOG.md`.
- **F14:** the team lead moved the CI build and test into the next PR. That's open for Matt to veto.

## Re-check
Under the review-cycle cap, the fix commits get one fresh re-check, scoped to those commits. The result is recorded below once it has run.
