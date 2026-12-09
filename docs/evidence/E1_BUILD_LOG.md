# E1 build log: Foundations (9 Dec 2026)

**Purpose:** evidence for criteria **01 (engineering decisions)**, **02 (working with the agent)** and **03 (review and quality)**. It records how Epic E1 was built by an orchestrated agent team and how it was checked.

**Session:** one Claude Code session, Opus 5.5 at medium effort as orchestrator. Every agent ran on Claude (opus; the contrarian and team lead at xhigh). PR #7, `feat/e1-foundations` into `dev`.

## How the work was split

| Phase | Agent (model / effort) | Story | Output | Tokens |
|---|---|---|---|---|
| 1 | fullstack-developer (opus / medium) | S1.1.1 runnable skeleton | solution, web project, EF Core + pgvector schema and migration, health checks, test projects, seams for phase 2 | 132,973 |
| 2 (parallel, worktree) | ui-developer (opus / medium) | S1.1.2 shell and errors | nav, error boundary, ProblemDetails, focus styles | 131,792 |
| 2 (parallel, worktree) | dotnet-developer (opus / medium) | S1.2.1 AI providers | `IQuestionGenerator`, `IEmbeddingProvider`, Fakes, startup validation, provider log line | 122,794 |
| Review | 6 first-pass + contrarian + team lead | all of E1 | 30 findings + 5 missed; verdict *approve with fixes*. See `reviews/2026-12-09-pr7-e1-foundations.md` | 857,386 |
| Fixes (parallel, worktrees) | ui-developer, dotnet-developer, tester (opus / medium) | accepted findings | U1–U5, N1–N3, T1–T8 (each new test shown to fail under its mutation) | 254,884 |

Phase 1 left named seams (`AddAiProviders`, `ValidateAiConfiguration`, `AddAppErrorHandling`, `UseAppErrorHandling`), so the two phase 2 agents could work in separate git worktrees without either editing `Program.cs`. The orchestrator merged the branches.

## Decisions

| Decision | Who | Why |
|---|---|---|
| Every story ships tests mapped to its Given/When/Then criteria, named `S1_x_y_ACn_...` | **Matt** (mid-build) | The criteria are what the work is reviewed against |
| Minimal `Document` / `Passage` schema in E1 with `vector(1024)` | Claude (orchestrator, with the advisor) | S1.2.1 must check the configured dimensions against the EF model, and S1.1.1 needs the `vector` extension, so E1 needs a vector column |
| Real providers stop startup with "not available yet" until E2/E3; never a silent Fake fallback | Claude | A user who asks for Claude must never get canned questions without knowing |
| Nav uses plain `NavLink` anchors with Fluent tokens, not `FluentNav` | **Matt**, after the review flagged the conflict | `FluentNav` 5.1 makes only one item tabbable, which fails S1.1.2 AC4 (keyboard). AC1 reworded in `BACKLOG.md` |
| Keep `Prep/GreysAnatomy.pdf` (14 MB, full book) and merge normally | **Matt** | The reviewers recommended against it (size, page count, metadata, UK status); Matt overruled |
| `WEB_PORT` sets the host port (default 8080) | Claude, during the manual acceptance check (before the review) | Port 8080 was taken on this machine by another project's container |
| Web `restart: on-failure:3`; db healthcheck over TCP | Claude, from review findings C2 and F15 | A config error should stop, not loop (trade-off: web isn't restarted after a Docker daemon or host restart; run `docker compose up -d` again). The socket healthcheck could pass during Postgres init |
| CI build and test brought forward to the next PR, before E2 | team lead (open for Matt to veto) | The new tests only run when someone remembers |

## Acceptance checks run by the orchestrator

Automated: `dotnet test ProMoq.slnx` gives **50 unit + 38 integration, all passing**. Both providers are Fake and Postgres runs through Testcontainers `pgvector/pgvector:pg17`.

Manual, S1.1.1 AC1, the Compose path, which has no automated test until CI. Each run used a fresh Compose project and volume and an empty env file, so it behaves like a clean checkout:

| Run | Command | Observed |
|---|---|---|
| Clean start | `WEB_PORT=8089 docker compose -p promoq-check --env-file <empty> up --build -d --wait` | db and web *Healthy*; `/health/live` 200, `/health/ready` 200; `/no-such-page` has title "Page not found · ProMoq" and an `h1`; no `Unhandled exception` or `connection refused` in the web log; log line names both providers as Fake |
| Earlier run (before fixes) | same, on port 8089 | `vector` extension present; tables `Documents`, `Passages`, `__EFMigrationsHistory`; an unknown `/api` route gave 404 `application/problem+json` |
| Config error | env file with `LLM_PROVIDER=Anthropic` and a placeholder key | web exits after 3 restarts (`exited`, RestartCount 3); log names `LLM_PROVIDER=Anthropic is not available yet`; the key value appears **0** times in the log |
| Browser, first fix (ui-developer, Chrome) | `dotnet run` (Development) + throwaway Postgres | inner `<main>` scroller: a 2000px block was appended to `<main>` by devtools JS inside a 360x640 iframe, and `<main>` scrolled; nav links stay neutral, not underlined. The re-check then found the inner scroller kept the old page's offset on navigation (R1) |
| Browser, R1 fix (ui-developer, Chrome) | same; tall pages made with devtools JS `main.style.minHeight = '4000px'` (not committed) | the document scrolls again: Library at y=1500 → nav to New mock opens at y=0 with focus on the h1; Back restores y=1200 exactly (JS click); PageDown with focus on a nav link scrolls the page; a 360x740 iframe has no horizontal scroll; md+ sidebar stays sticky. The brand link is still underlined and brand-coloured (logged, not fixed) |

## What was caught along the way
- The phase 1 agent found that bare `npx @tailwindcss/cli` can't resolve `@import "tailwindcss"`. Tailwind is now pinned in `package.json` and installed with `npm ci`.
- The secret scan's high-entropy rule flagged long test method names, and once `Password=none` in a test connection string. The agents renamed or removed them rather than bypass the scan.
- Merging the parallel fix branches broke one test: the UI fix added a class to `<code>`, and the .NET fix's test matched a bare `<code>`. The orchestrator fixed the pattern; 88/88 passing.
- Port 8080 on this machine belongs to another project's container. The orchestrator left that container running and made the port configurable.

## Follow-ups (deferred by the review)
- **Next PR:** CI job for build, unit and integration tests and the Docker image build, plus a Compose smoke step (F14, F23, F13).
- **Delivery hygiene:** pin image tags (Dockerfile, compose, test factory), password comment in `.env.example`, Npgsql GSS log noise (F16–F18).
- **First `/api` endpoint:** always write ProblemDetails whatever the Accept header; map `BadHttpRequestException` to 400 (F11/F20).
- **E3:** model-ID format check (C3); AI work only from a user event or once interactive (prerendering runs `OnInitializedAsync` twice); room in `IQuestionGenerator` for the S3.2.3 check.
- **Before E2 UI work:** an inner dev loop (Postgres on 127.0.0.1 through a Compose profile, `UserSecretsId`). `dotnet run` outside Development can't find static assets.
- **E6 Playwright:** a journey that scrolls a long page, navigates through the nav and asserts the new page opens at the top (`window.scrollY == 0`, document is the scroller). Also check the header brand link, which still gets Fluent's underline.
