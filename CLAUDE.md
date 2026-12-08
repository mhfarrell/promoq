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
- Claude Code may merge a PR into `dev` once a fresh review has passed. Matt merges `dev` into `main`.
- Enforced in layers. Client side (detects Claude Code by its marker variable, so people are unaffected): `.githooks/pre-commit` (no AI commits on `main`), `.githooks/pre-push` (no AI pushes to `main` or `dev`), `commit-guard` (blocks `--no-verify` on commit and push, `core.hooksPath` changes and clearing the marker) and `branch-guard` (`gh pr merge` only into `dev`; no `--auto`, no re-targeting at `main`, no API merges; blocks if it can't confirm the base). **Server side, authoritative:** GitHub branch protection on `main` and `dev` requires a PR and a passing `secret-scan` check, with no force pushes or deletions, and applies to admins. Claude Code uses Matt's GitHub login, so GitHub can't tell the two apart: protection stops direct pushes, while the client-side hooks stop Claude Code merging into `main`.

## Tech stack
| Layer | Choice | Conventions |
|---|---|---|
| Backend | C# on current LTS .NET, ASP.NET Core | nullable on, async with `CancellationToken`, ProblemDetails errors, secrets via user-secrets / env vars |
| UI | Blazor | components in `Components/`, code-behind `*.razor.cs` when logic grows, no secrets or prompts in client code |
| Styling | Tailwind CSS | utility classes in markup; built by the Tailwind CLI as part of the build, output not hand-edited |
| Data | PostgreSQL + Entity Framework Core (Npgsql) | code-first migrations, one migration per schema change, never edit an applied migration |
| Unit / integration tests | xUnit + FluentAssertions + Moq | LLM provider always mocked; integration tests use `WebApplicationFactory` and a real Postgres (Testcontainers) |
| End-to-end tests | Playwright for .NET on NUnit | main user journeys only; NUnit because Playwright ships first-party NUnit fixtures |
| API tests | Postman collection, run in CI with Newman | collection and environment files in `tests/api/`, no secrets in them |
| Delivery | Docker + Compose (how it runs), GitHub Actions | `deploy/docker/Dockerfile`, `compose.yaml`; CI: build, test, lint, secret scan, image build; deploy must stay zero-cost |
| Kubernetes | Skeleton only in `deploy/k8s/` | validated in CI (kustomize + kubeconform), never deployed; always pass `--context kind-promoq`, never the default kube context |

Disclosed non-Claude tools: Postman/Newman (API tests). Add any others here as they're used.

Decided: one web project, `src/ProMoq.Web`, with Blazor Interactive Server. Open: where the Docker image is hosted for the live URL (free tier).

## Layout
- `src/ProMoq.Web/`: the one application project (Blazor Interactive Server; serves UI and API). Keep it a single project; split only with a recorded reason
- `tests/`: `*.UnitTests` and `*.IntegrationTests` (xUnit), `*.E2ETests` (Playwright + NUnit), `api/` (Postman)
- `deploy/`: Dockerfiles, Kubernetes manifests; `.github/workflows/`: CI/CD
- `.claude/`: project agents, skills, hooks (`settings.json` wires hooks)
- `docs/spec/`: specs and plans; `docs/playbooks/`: reusable team workflows; `docs/evidence/`: interview evidence
- `.githooks/`: git hooks (pre-commit secret scan)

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

Delegate by area; keep briefs short and ask for short reports. Never route work to non-Claude models.

## Reviews (`.claude/skills/`)
**Independent review rule:** work is never validated in the context window that produced it.
- Reviewers are fresh agents (never `fork`). Brief them only with the target, the diff command, a neutral one-line purpose taken from the PR or commit message, and the findings format. Don't include the author's reasoning, design rationale or what was already checked.
- The author reports findings verbatim and doesn't dismiss them. Disagreements go to a fresh `senior-contrarian` or to Matt.
- A fix to review findings is re-checked by another fresh review, not by the author's own tests.
- The advisor sees the author's transcript, so it doesn't count as an independent review.

- `/specialist-review [target]`: one area specialist; for single commits and small diffs.
- `/deep-review [target]`: UI, .NET, tester and full-stack in parallel (several for large changes, max 6), then the senior contrarian, then the team lead decides. Writes `docs/evidence/reviews/`.

## Hooks (`.claude/settings.json`)
- **Secret check:** `.githooks/pre-commit` runs `.claude/hooks/secret-scan.mjs` on staged changes, and CI (`ci.yml`) runs it on every PR as a backstop. Session start enables the git hook (`core.hooksPath`); `commit-guard` blocks `--no-verify` and any change to `core.hooksPath`. Never bypass it; fix what it reports.
- **Branch protection:** see Branching above. Session start warns when the current branch is `main`.
- **Progress backup:** on Stop, PreCompact and SessionEnd (including `/clear`), pending work (uncommitted changes or unpushed commits) is saved to `.claude/progress/latest.md` (gitignored). Session start reloads it; confirm with the user before continuing from it.
