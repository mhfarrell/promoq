# ProMoq

Mock-exam engine: users upload their own study PDFs, pick an exam, and get generated MCQs with a checking step. Spec: `docs/spec/PROMOQ.md`.

## Rules for this repo
- Build with Claude models only (launch with `claude-direct`); disclose any other tool used.
- Log evidence for the five assessment criteria in `docs/evidence/`.
- `Prep/` is public ideation material. `Private/` (gitignored) holds the brief, recruiter email, job ad and brief breakdown; never commit those or any third-party contact details.
- Demo content must be licensed for LLM use (Gray's 1918 or Wikipedia; not OpenStax).

## Branching
- `main`: stable, **Matt only**. Claude Code never commits, pushes or merges to `main`.
- `dev`: the integration branch. Claude Code never pushes to it directly; changes arrive by PR.
- Work on a feature branch from `dev` (`git switch dev && git pull && git switch -c <type>/<short-name>`), push it, and open the PR with `gh pr create --base dev`.
- Other Claude sessions can share this working tree and switch its branch mid-run: check `git branch --show-current` before editing, and run a long multi-agent job in its own `git worktree`. Create those worktrees yourself (`git worktree add -b <branch> .claude/worktrees/<name> <sha>`) and pass the path in the brief: the Agent tool's `isolation: "worktree"` bases them on a stale commit here. Have each agent confirm its HEAD first (`.claude/worktrees/` is gitignored). A new worktree has no `node_modules`. The build restores it (`TailwindBuild` runs `npm ci`), but not with `-p:SkipTailwind=true`, so never skip Tailwind before running the integration tests: the served-CSS test needs the built CSS.
- Claude Code may merge a PR into `dev` once a fresh review has passed: it approved with no findings, or its fixes had their one re-check (see the review-cycle cap below) and no critical, high or behaviour-changing medium finding is left unfixed. Fixes for the re-check's other findings may merge without another review; flagging them to Matt is informational, not a wait. Matt merges `dev` into `main`. To merge: push, wait with `gh pr checks <n> --watch` (run it again if it says no checks are reported yet; `secret-scan` is required), then run `gh pr merge <n> --merge` as a command of its own (`branch-guard` blocks a merge chained with a PR edit or API call).

### Guards are a soft gate, not a hard one
Matt's decision (8 Dec 2026): for a small project, client-side guards plus GitHub branch protection are enough. The risks are accepted knowingly:

| Layer | What it does | Hard or soft |
|---|---|---|
| GitHub branch protection on `main` and `dev` | Requires a PR and a passing `secret-scan` check; no force pushes or deletions; applies to admins | **Hard** for direct and force pushes. **Not** for merges: 0 approvals are required, and Claude Code uses Matt's login |
| CI `secret-scan` on every PR | Scans the PR's changes, wherever they came from | **Hard** for merging (required check), within what its patterns recognise |
| `.githooks/pre-commit`, `.githooks/pre-push` | No AI commits on `main`, no AI pushes to `main` or `dev`, secret scan | Soft: runs on the agent's own machine and trusts the `CLAUDECODE` marker |
| `commit-guard`, `branch-guard` (Claude Code hooks) | Block `--no-verify`, hook-path and marker tampering, merges outside `dev`, API merges and re-targeting | Soft: pattern matching on command text |

**Why the guards are soft:**
- **One identity.** Claude Code acts with Matt's GitHub credentials, so GitHub can't tell an AI merge from Matt's. Anything the client-side guards miss, GitHub allows, including a merge into `main`.
- **Pattern matching can't be complete.** A shell offers endless equivalent spellings: scripts written to a file and run, aliases, variables, abbreviations, other tools. Three independent reviews each found new bypasses.
- **The guards run where the agent runs.** The hook scripts and `.githooks/` live in the working tree, which Claude Code can edit; the `CLAUDECODE` marker is self-reported.
- **They catch mistakes, not intent.** They stop an agent drifting onto `main` or skipping a check by habit. They wouldn't stop an agent set on getting round them.
- **A guard that can't start fails open.** The guards block on their own internal errors. But if Node can't load a guard at all (for example a bad path or a syntax error), Claude Code treats the hook as failed and runs the command.

**Known gaps, accepted rather than chased** (from four rounds of independent review): commands written to a script file and then run; shell aliases and functions; variables holding command names; tools other than `git` and `gh` that talk to GitHub; editing the guard scripts or `.githooks/` themselves.

**Tests:** `node --test .claude/hooks/tests/guards.test.mjs .claude/hooks/tests/git-hooks.test.mjs .claude/hooks/tests/learn.test.mjs` (also run in CI). Add a case for every bypass or false positive found.

**What a hard gate would need:** a separate GitHub identity for Claude Code (a bot account with write access), plus a ruleset that lets only Matt update `main`. GitHub would then refuse the merge whatever command was used.

**Rule for Claude Code:** treat every guard as a hard rule even though it's enforced softly. Never look for a way round one; if a guard blocks legitimate work, stop and ask Matt.

## Tech stack
| Layer | Choice | Conventions |
|---|---|---|
| Backend | C# on current LTS .NET, ASP.NET Core | nullable on, async with `CancellationToken`, ProblemDetails errors, secrets via user-secrets / env vars |
| UI | Blazor Interactive Server + Fluent UI Blazor | components in `Components/`, code-behind `*.razor.cs` when logic grows, no secrets or prompts in client code |
| Styling | Tailwind CSS | Fluent UI owns components and theming, Tailwind only layout and spacing; utility classes in markup; built by the Tailwind CLI as part of the build, output not hand-edited |
| Data | PostgreSQL + pgvector + Entity Framework Core (Npgsql) | code-first migrations, one migration per schema change, never edit an applied migration; `dotnet ef migrations add` needs `ConnectionStrings__Default` set to any value (no database needed), but `migrations remove` connects (the installed EF tools have no `--offline`), so to undo an unapplied migration delete its two files and restore `AppDbContextModelSnapshot.cs` from the commit before that migration (`git restore --source=<commit> <path>`; if the snapshot isn't in that commit, delete it too) |
| Unit / integration tests | xUnit + FluentAssertions + Moq | FluentAssertions for every assertion (no `Assert.*`), pinned to 7.x because v8 needs a paid licence for commercial use; both AI providers (Claude, Voyage) always Fake or mocked here, real only in the AI evaluation suite; integration tests use `WebApplicationFactory` and a real Postgres (Testcontainers) |
| AI providers | Claude (generation, validation) and Voyage AI (embeddings) | behind `IQuestionGenerator` and `IEmbeddingProvider`; `Fake` implementations for tests and keyless runs; no AI calls after a mock is generated |
| AI evaluation | Real-provider suite, run on demand (not in CI) | retrieval, accuracy, citation validity, ambiguity, prompt injection; results to `docs/evidence/` |
| End-to-end tests | Playwright for .NET on NUnit, with FluentAssertions | main user journeys only; NUnit because Playwright ships first-party NUnit fixtures; Playwright's own `Expect(...)` for page state (it auto-waits), FluentAssertions for everything else |
| Delivery | Docker + Compose (how it runs), GitHub Actions | `deploy/docker/Dockerfile`, `compose.yaml`; CI runs `secret-scan` and `hook-tests` on every PR, plus `deploy-config` when deploy files change; a .NET build and test job is planned for E6 (update this line when it lands), so until then prove Linux-specific behaviour in `mcr.microsoft.com/dotnet/sdk:10.0`; deploy must stay zero-cost |
| Kubernetes | Skeleton only in `deploy/k8s/` | validated in CI (kustomize + kubeconform), never deployed; always pass `--context kind-promoq`, never the default kube context |

Disclosed non-Claude tools: Voyage AI (embedding model used by the app at runtime, not for building it). Add any others here as they're used.

Decided: one web project, `src/ProMoq.Web`, with Blazor Interactive Server. Local Compose only; a live URL is out of scope (Matt, 9 Dec 2026; see `docs/spec/BACKLOG.md`).

## Layout
- `src/ProMoq.Web/`: the one application project (Blazor Interactive Server; serves UI and API). Keep it a single project; split only with a recorded reason
- `tests/`: `*.UnitTests` and `*.IntegrationTests` (xUnit), `*.E2ETests` (Playwright + NUnit), `*.AiEvals` (real-provider evaluation suite)
- `deploy/`: Dockerfiles, Kubernetes manifests; `.github/workflows/`: CI/CD
- `.claude/`: project agents, skills, hooks (`settings.json` wires hooks)
- `docs/spec/`: specs and plans; `docs/playbooks/`: reusable team workflows; `docs/evidence/`: interview evidence
- `.githooks/`: git hooks (pre-commit secret scan)

## Shell and naming (every agent)
- Windows with Git Bash. In a worktree-isolated run, send one simple command per call from the worktree root: no `cd … &&` chains, heredocs piped into interpreters, or scripts with computed paths, which the isolation check refuses. Create and change files with Write/Edit. Prefix `git show <ref>:<path>` with `MSYS_NO_PATHCONV=1`, because Git Bash rewrites the colon path. Pass file paths to native programs (`dotnet run -- <path>`, test probes) as `C:/…`, never `/c/…`, which they read as `C:\c\…`.
- The secret scan blocks any token of 32+ characters with upper case, lower case and a digit whose character variety (Shannon entropy) is high. A name **under 32 characters can't trigger it** (counting any `_`, `-`, `/`, `+` or `=` text it is joined to): keep test method names below that (`S3_2_3_AC1_` plus two or three short words). Generated EF migration IDs (`YYYYMMDDHHMMSS_Name`) count too, so keep migration names to 16 characters or fewer. If one is still blocked, drop words rather than bypass the scan. Never put password- or key-like literals in tests.

## Agent team (`.claude/agents/`)
| Agent | Use for | Model |
|---|---|---|
| `team-lead` | planning, architecture, splitting work, final say on deep reviews | opus medium (xhigh in deep-review) |
| `ui-developer` | pages, components, styling, accessibility | opus medium |
| `dotnet-developer` | C# APIs, services, data access, background jobs | opus medium |
| `fullstack-developer` | cross-layer features, CI/CD, Docker, hosting | opus medium |
| `tester` | unit, integration and e2e tests; test review | opus medium |
| `researcher` | docs, library and licence lookups (read-only) | sonnet |
| `senior-contrarian` | challenging plans and review findings (read-only) | opus xhigh |

Delegate by area; keep briefs short and ask for short reports. Never route work to non-Claude models. Split build work so one agent handles one feature (roughly 50 tool calls or fewer): every call re-reads the whole context, so one long agent costs far more than two short ones (E2's single backend agent used 161 calls and 28M input tokens, about half the session). An external SDK integration is its own feature: give the client (request, parsing, tests against a mocked handler) to one agent, and DI wiring, config and docs to another (E3's Claude client did both: 137 calls, 17M tokens). Shared constants that two agents must agree on (limits, IDs, message text) go in the contracts commit before launch, never in a message afterwards: a late message re-ran a finished agent and left the constants duplicated.

## Reviews (`.claude/skills/`)
**Independent review rule:** work is never validated in the context window that produced it.
- Reviewers are fresh agents (never `fork`). Brief them only with the target, the diff command, a neutral one-line purpose taken from the PR or commit message, and the findings format. Don't include the author's reasoning, design rationale or what was already checked.
- The author reports findings verbatim and doesn't dismiss them. Disagreements go to a fresh `senior-contrarian` or to Matt.
- **Review cycles are capped** (Matt, 9 Dec 2026). A fix to review findings gets **one** re-check by a fresh reviewer, not the author's own tests. Why: on PRs #4 and #5 three rounds each produced shrinking findings (medium, then low, then wording); on larger PRs that becomes excessive.
  - **Scope:** the re-check covers the fix commits. The reviewer may read surrounding code to see whether a fix broke something nearby, but reports only on the fixes. In every case it's one round:
    - **Fixes under about 600 changed lines (Matt, 9 Dec 2026):** use one fresh area agent per area the fixes touch (`ui-developer`, `dotnet-developer`, `tester`, `fullstack-developer`), in parallel. Brief each as in `specialist-review` step 3, plus that area's file list.
      - There are no contrarian or team-lead passes, unless a reviewer reports a critical, high or behaviour-changing medium.
      - Only those findings then go to a fresh `senior-contrarian` and the `team-lead` (`effort: "xhigh"`), in the same round.
    - **Fixes of about 600 changed lines or more:** run a `deep-review` limited to the fix commits, whatever the number of areas.
    - **Why:** the E2 and E3 re-checks ran as full deep-reviews (about 5.7M and 7.1M tokens) and found only lows once the team lead had ruled.
  - **Severity is the reviewer's label**, never the author's. If a finding was escalated, or the re-check was a `deep-review`, it's the team lead's final call. Each medium carries the findings format's `Changes behaviour` field; a medium without it counts as `yes`.
  - **Critical, high, or a medium that changes behaviour:** fix it, then ask Matt whether to run another round. An approved extra round is one more single re-check under these same rules. If Matt declines it, the fixed finding no longer blocks the merge; an unfixed one blocks until Matt waives it.
  - **Any other finding** (low, or a medium that doesn't change behaviour, such as a doc contradiction or a test gap for unchanged behaviour): fix it, cover it with a test where one applies, record it in the PR or evidence log, with no further round. Mention any such medium to Matt in the PR description.
- The advisor sees the author's transcript, so it doesn't count as an independent review.

- `/specialist-review [target]`: one area specialist; for single commits and small diffs.
- `/learn [session]`: retrospective on the last session or block of work; tunes agents, skills, CLAUDE.md, memory and settings from the session digests to cut errors, tokens and time.
- `/security-audit [target]`: dependency and secret scans, then a fresh reviewer on ProMoq's threat checklist, with high and critical findings challenged by the senior contrarian. Writes `docs/evidence/security/`.
- `/deep-review [target]`: UI, .NET, tester and full-stack in parallel (several for large changes, max 6), then the senior contrarian, then the team lead decides. Writes `docs/evidence/reviews/`.

## Hooks (`.claude/settings.json`)
- **Secret check:** `.githooks/pre-commit` runs `.claude/hooks/secret-scan.mjs` on staged changes, and CI (`ci.yml`) runs it on every PR as a backstop. Session start enables the git hook (`core.hooksPath`); `commit-guard` blocks `--no-verify` and any change to `core.hooksPath`. Never bypass it; fix what it reports.
- **Branch protection:** see Branching above. Session start warns when the current branch is `main`.
- **Session digest:** on Stop, PreCompact and SessionEnd, `learn-digest.mjs` writes a compact digest of the session (tokens per agent, errors, hook blocks, repeats) to `.claude/learn/pending/` (gitignored), with no model calls. Session start mentions pending digests; `/learn` turns them into setup fixes.
- **Progress backup:** on Stop, PreCompact and SessionEnd (including `/clear`), pending work (uncommitted changes or unpushed commits) is saved to `.claude/progress/latest.md` (gitignored). Session start reloads it; confirm with the user before continuing from it.
