# ProMoq

Mock-exam engine: users upload their own study PDFs, pick an exam, and get generated MCQs with a checking step. Spec: `docs/spec/PROMOQ.md`.

## Rules for this repo
- Build with Claude models only (launch with `claude-direct`); disclose any other tool used.
- Log evidence for the five assessment criteria in `docs/evidence/`.
- `Prep/` is public ideation material. `Private/` (gitignored) holds the brief, recruiter email, job ad and brief breakdown; never commit those or any third-party contact details.
- Demo content must be licensed for LLM use (Gray's 1918 or Wikipedia; not OpenStax).

## Layout
- `src/`, `tests/`: application and tests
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
- `/specialist-review [target]`: one area specialist; for single commits and small diffs.
- `/deep-review [target]`: UI, tester and full-stack in parallel (several for large changes, max 6), then the senior contrarian, then the team lead decides. Writes `docs/evidence/reviews/`.

## Hooks (`.claude/settings.json`)
- **Secret check:** `.githooks/pre-commit` runs `.claude/hooks/secret-scan.mjs` on staged changes. Session start enables it (`core.hooksPath`). `git commit --no-verify` is blocked. Never bypass it; fix what it reports.
- **Progress backup:** on Stop, PreCompact and SessionEnd (including `/clear`), pending work (uncommitted changes or unpushed commits) is saved to `.claude/progress/latest.md` (gitignored). Session start reloads it; confirm with the user before continuing from it.
