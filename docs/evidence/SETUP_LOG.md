# Setup log: repo, agent team, hooks and stack (8 Dec 2026)

**Purpose:** evidence for criteria **02 (working with the agent)**, **03 (review and quality)** and **04 (getting it live)**. It records how Matt directed Claude Code through the project setup, what Claude challenged or caught, and what it cost.

**Session:** one Claude Code session, Opus 5.5 at medium effort as orchestrator. Started with `claude-direct`, so it bypassed the OmniRoute gateway; the transcript shows only `claude-opus-5-5`, so the whole session ran on Claude, unlike the ideation session. **No application code yet.** Output was repo structure, config, hooks, agent and skill definitions, deployment files and docs (PR #1).

---

## How Matt directed the work

| # | Matt's direction (paraphrased) | What Claude did | Decision and who made it |
|---|---|---|---|
| 1 | "Have I set up the folder structure properly?" | Audited it: `agent-team/.claude/` was nested, so Claude Code would never load it; a `memory/` folder that nothing reads; empty folders git won't track; private interview material with no ignore rule | Claude recommended a layout |
| 2 | "Tweak it so it's laid out correctly" | Moved `.claude/` to the root, created `docs/spec`, `docs/evidence`, `docs/playbooks`, `src`, `tests`, CI folder, `CLAUDE.md`, README, `.gitignore`; `git init` | Layout: Claude, approved by Matt |
| 3 | "Create a git project, it can be public" | Scanned the docs for contact details, keys and recruiter info before pushing; named the repo `promoq` (portfolio-friendly, doesn't name the interview) | Repo name: Claude, Matt accepted |
| 4 | "Include Prep, nothing sensitive in there" | **Checked anyway** before publishing: the recruiter email had a third party's mobile number and a confidentiality notice; the photo had no GPS data. Held the email back and said why | Claude declined one file; Matt then agreed |
| 5 | "Delete the repo and recreate it, sensitive files in a gitignored folder; cleaner for history" | Found that `BRIEF_BREAKDOWN.md` also held the mobile number and salary, so moved it to `Private/` too. Deletion needed a GitHub permission Claude didn't have: **Matt granted it himself** through the device login | Repo recreated with one clean commit. Destructive step: Matt's explicit instruction |
| 6 | Specified the agent team (UI, .NET, full-stack, team lead, researcher, tester, senior contrarian) and the two review pipelines | Built them (see below) and interpreted three loose points, saying so up front | Team and pipelines: **Matt's design**. Mechanisms: Claude |
| 7 | Stated the tech stack ("arbitrarily decided"), then **"challenge me if it's not appropriate"** | Checked it against the brief and job spec, then challenged it (below) | Matt chose; Claude challenged; Matt decided Kubernetes |
| 8 | "Show a Kubernetes skeleton but keep to Docker" | Compose as the run path, Kubernetes manifests checked in CI, never deployed | **Matt's call** |
| 9 | "Create a gitignored `.env` and a template" | `.env` with a random 32-character DB password (never printed); `.env.example` kept as the template | Claude |
| 10 | "Sanity check my setup, include token cost, document decisions" | Ran the project's own `specialist-review` skill on PR #1 (results below), totalled tokens from the transcript, wrote this log | Claude |
| 11 | "Don't include the cost, just token usage" | Replaced the totals with `/cost` token figures, no prices | **Matt** |
| 12 | "Single web project, keep it simple" | Settled the `src/` layout the review had flagged: one `src/ProMoq.Web` | **Matt** |
| 13 | **"Review agents should run without context: you don't validate your own work within your own context window"** | Wrote it into `CLAUDE.md`, both review skills and Claude's memory (rule below) | **Matt's principle** |
| 14 | "Fix all the findings" | Fixed all 7, then had them re-checked by a fresh reviewer, not by Claude's own tests | **Matt** |
| 15 | **"AI should be blocked from committing to main; we need a dev working branch"** | Git hooks plus a merge guard, and a `dev` branch (below) | **Matt's requirement**; enforcement design by Claude |

## Matt's design vs Claude's interpretation
Matt specified **what** the team and review process are. Claude chose **how** to implement three loose points and said so before building:
- **"Git commit has a secret check":** a real git `pre-commit` hook, not only a Claude Code hook, so `git add && git commit` and `commit -a` are caught. A Claude Code hook blocks `--no-verify` and switches the git hook on automatically.
- **"Clear and stop backup progress if any are pending":** hooks can't trigger `/clear` (found during ideation), so it's a mechanical backup. On Stop, PreCompact and SessionEnd, pending work is saved to a gitignored file: uncommitted changes, unpushed commits, and the last request and reply. SessionStart reloads it.
- **Skill names:** `specialist-review` and `deep-review`, because `code-review` and `/review` are already built-in commands.

## Where Claude challenged Matt
**Stack** (decided by Matt, challenge requested). The brief's own notes say C#/.NET with Postgres "is exactly their environment", so the core was kept. Challenged:

| Challenge | Why | Outcome |
|---|---|---|
| Kubernetes | About 2 evenings left; hosted Kubernetes isn't free; one container plus a database doesn't need an orchestrator | **Matt: skeleton only, Docker is the real path** |
| xUnit and NUnit together | Two frameworks invite "why?"; Playwright for .NET also supports xUnit | **Matt: keep both.** xUnit for unit and integration tests, NUnit for the Playwright front-end tests |
| FluentAssertions | Version 8 needs a paid licence for commercial use; pin v7 or use the AwesomeAssertions fork | **Matt: use FluentAssertions, and more widely**: in every test project, including the NUnit Playwright tests, instead of `Assert.*`. Pinned to 7.x (Apache 2.0) to avoid the v8 licence |
| Postman | Overlaps the xUnit integration tests | Kept, repositioned as a smoke test against the deployed app, and disclosed as a non-Claude tool. **Dropped on 9 Dec** by Matt to keep scope down |
| Postgres | Supported rather than challenged: pgvector gives retrieval over the uploaded PDFs without a separate vector database | Kept |

**Publishing:** Claude checked Matt's "nothing sensitive" before publishing and found the third-party phone number twice (step 4 and step 5).

## What testing and review caught
| Caught by | Problem | Fix |
|---|---|---|
| Scratch-repo tests | Anthropic keys also matched the OpenAI rule, so each was reported twice | Rule narrowed |
| **The hook itself, live** | The commit guard blocked Claude's own test command: a `sed -n` later in the line looked like `commit -n` | Scoped to the `git commit` arguments; 7-case retest |
| Advisor review (stronger model) | `pre-commit` saved without the executable bit, so Linux and macOS clones would skip it **silently** | Executable bit set |
| Advisor review | The password rule flagged ordinary C# (`user.Password = request.Password`); with `--no-verify` blocked, agents would get stuck | Narrowed to connection-string syntax; retested |
| Advisor review | Backup only tested on a fake transcript | Tested on this session's real transcript |
| Local validation | Standard .NET runtime image has no `wget`, so the Compose health check would always fail | Switched to the Alpine image |
| Local validation | **The default `kubectl` context was another project's Azure Kubernetes cluster.** It was unreachable and the check was a dry run, so nothing was sent | Every Kubernetes command now names `--context kind-promoq`, and `CLAUDE.md` makes it a rule |
| CI (GitHub Actions) | Compose and Kubernetes manifests validated (kubeconform) | Passed |

### Sanity review of PR #1 (`/specialist-review 1`)
One `fullstack-developer` reviewer (Opus, medium): 36 files, about 1,050 lines, 2m 23s. **Verdict: approve with fixes.** Claude reproduced the two most important findings before reporting them.

| Severity | Finding | Checked by Claude |
|---|---|---|
| medium | The secret scan misses `POSTGRES_PASSWORD=…`, `POSTGRES_PASSWORD: "…"` and connection strings without a trailing `;`: the formats this repo actually uses. API-key rules are unaffected | **Reproduced**: all 3 got through |
| medium | The Dockerfile restores only `ProMoq.Web.csproj`, but `CLAUDE.md` describes several projects under `src/`. The layout has to be decided one way | Yes, the two files disagree |
| medium | The `cp .env.example .env && docker compose up` in the `compose.yaml` comment fails: the template's password is empty and `:?` rejects empty values | Yes |
| low | The README claims CI build, test and secret scan; only the deploy-config workflow exists, and the secret scan is local only | Yes |
| low | The commit guard blocks `git log --grep commit -n 3`, and it can be bypassed with `git -c core.hooksPath=…` | **Reproduced** the false positive |
| low | `actions/checkout@v4`, the kubeconform download and `@tailwindcss/cli@4` aren't pinned or checksummed | Yes |
| low | deep-review never routes C# to `dotnet-developer` | Yes, but that follows **Matt's pipeline design** (first pass: UI, tester, full-stack), so it's his call |

The review also confirmed that the Kubernetes manifests are sound, no private material is in the diff, and the hook logic works on Git Bash and Linux.

**Lesson:** the scratch tests passed because they used the patterns Claude had in mind. An independent reviewer tested the formats the repo actually contains and found the gaps. The same pattern showed up with the advisor earlier in the session.

## Independent review (Matt's rule, direction 13)
Matt's point: a reviewer that shares the author's context inherits the author's assumptions. Encoded as:
- **Reviewers are fresh agents, never forks.** The brief contains only the target, the diff command, a neutral purpose taken from the commit or PR text, and the findings format. It never contains the author's reasoning or what the author already tested.
- **The author reports findings verbatim** and may mark them reproduced, but never drops or downgrades one. Disagreements go to a fresh `senior-contrarian` or to Matt.
- **Fixes are re-checked by another fresh review**, not by the author's own tests.
- **The advisor doesn't count**: it reads the author's transcript.

The evidence that this matters is in this session. Claude's tests passed every time, and the two independent reviews still found real gaps.

## Branch model (Matt's requirement, direction 15)
| Branch | Who writes | How |
|---|---|---|
| `main` | **Matt only** | Matt merges `dev` → `main` |
| `dev` | PRs only | Claude merges a feature PR after a fresh review passes |
| feature branches | Claude | Branched from `dev`, PR with `--base dev` |

Enforced in layers. Claude Code marks its shells with `CLAUDECODE`, so the git hooks can tell AI from people:
- `.githooks/pre-commit` rejects AI commits on `main`; `.githooks/pre-push` rejects AI pushes to `main` or `dev`. These work at the git level, so rephrasing the command doesn't get around them.
- The `branch-guard` Claude Code hook blocks `gh pr merge` into `main` and API merges. If it can't confirm a PR's base branch, it blocks the merge.
- Session start warns when the current branch is `main`.
- Tested: 9 git-hook cases (human vs AI on `main`, `dev` and a feature branch) and 6 merge-guard cases, all correct.

## Fixes to the sanity-review findings (direction 14)
All 7 fixed:
- **Secret check:** now catches `POSTGRES_PASSWORD=…` style and unterminated connection strings, blocks Kubernetes Secret manifests, and runs in CI on every PR (`ci.yml`) as a backstop.
- **Commit guard:** parses real git commands instead of text, and blocks `core.hooksPath` overrides.
- **Compose:** works with no `.env`.
- **Pinning:** actions pinned to a commit SHA, kubeconform checksum verified, Tailwind pinned to 4.3.5.
- **README:** says "planned" for CI jobs that don't exist yet.
- **Deep review:** `dotnet-developer` joins the first pass.

Tested against the whole repo (clean) and planted secrets (6 caught, 4 ordinary code lines left alone).

**The guard caught Claude twice while it was being built.** First it blocked Claude's test command, whose test strings looked like a bypass. Then it blocked Claude's own commit, because the commit message *described* the `--no-verify` fix. The second showed the raw-text check was too blunt, so it was rewritten to parse real git commands; 24 cases now pass. Test cases now live in a file so the live hook doesn't read them as commands.

### Re-check by a fresh reviewer
A fresh `fullstack-developer` (Opus, medium) was briefed only with `git diff 597a004...9d55f87`, the commit messages and the findings format. **Verdict: approve with fixes.** Reported as given:

| Severity | Finding |
|---|---|
| **high** | `git push --no-verify` skips the new pre-push hook, so Claude could push to `main` or `dev`; the commit guard only checks `--no-verify` on `commit` |
| medium | The merge guard doesn't look inside quoted sub-shells (`bash -c "gh pr merge 12"`); `gh pr edit 12 --base main && gh pr merge 12` passes because the base is checked before the command runs; `--auto` and the GraphQL `mergePullRequest` mutation aren't covered. Recommends GitHub branch protection on `main` as the authoritative control |
| low | Both git hooks trust `CLAUDECODE` from the environment, so `env -u CLAUDECODE git push …` passes |
| low | `git config unset core.hooksPath` (Git 2.46+ syntax) isn't caught |
| low | The "Credential variable" rule flags non-secrets like `TOKEN_ENDPOINT=https://…` or `SECRET_NAME: promoq-secrets` (the `secret-scan:allow` marker is the escape hatch) |

The reviewer also independently confirmed the pinned checkout SHA, the kubeconform checksum file and the Tailwind version, and that this PR's own CI secret scan passes.

**Lesson:** the high finding is a gap Claude's own 15 test cases couldn't have found, because Claude wrote the cases around the mechanisms Claude had built. Each layer of client-side hooks can be bypassed in a new way; the reviewer's point that **server-side branch protection** has to be the real control is the design lesson.

### Round 2 fixes and a second fresh re-check
Matt: "yes, fix these", which covered the five findings and turning on GitHub branch protection.
- **Fixes:**
  - `git push --no-verify` blocked.
  - Clearing the Claude Code marker variable blocked.
  - `git config unset core.hooksPath` blocked.
  - Merges only into `dev`; `--auto`, re-targeting at `main` and GraphQL merges blocked.
  - Shell sub-commands checked.
  - Reference names and URL values no longer flagged by the secret scan.
- **Tests:** 36 commit-guard, 16 merge-guard and 9 git-hook cases, all correct.
- **Branch protection on `main` and `dev`:** PR required, `secret-scan` check required, applies to admins, no force pushes or deletions.

A new fresh reviewer (briefed with `git diff 8a91d9c...a8a965a` and the commit message only) returned **approve with fixes** and **ran the hooks to prove each bypass**:

| Severity | Finding |
|---|---|
| medium | Combined shell flags (`bash -lc "gh pr merge 42"`, `bash -lc "git commit --no-verify …"`) skip the sub-shell check, which is a **regression** in the commit guard |
| medium | Re-targeting a PR through the REST or GraphQL API, then merging in the same command, isn't blocked |
| low | Git accepts abbreviated options, so `--no-veri` skips the pre-push hook |
| low | `git config --remove-section core`, `GIT_CONFIG_*` env variables and `env --unset=CLAUDECODE` still drop the hooks or the marker |
| low | The tamper check runs on quoted text, so a commit message or `grep` mentioning the marker gets blocked |
| low | Excluding URL values hides URL-shaped secrets (Slack webhooks, and database URLs with a password embedded after the user name) |
| note | The REST merge pattern misses `$PR` variables. Branch protection with 0 approvals stops pushes, not merges, so it isn't authoritative for merges into `main` |

**What three review rounds show:** every round of client-side text matching closed some bypasses and opened or exposed others. Text matching on shell commands can't be made complete. The fix that holds is **structural**: give Claude Code its own GitHub identity that has no right to merge into `main`, or require an approval that only Matt can give. That decision is Matt's.

### Matt's decision: a soft gate is enough (direction 16)
Claude offered three options: a bot account (hard gate), best-effort guards, or required approvals (which would block Matt too). **Matt chose best-effort guards: "enough for a little project, but highlight the risks and why guards are only a soft gate, not a hard one."**
- **All 7 round-3 points fixed:**
  - Combined shell flags (`-lc`) now checked.
  - API re-targeting blocked, and a merge must be a separate command from any edit.
  - Abbreviated `--no-veri` blocked.
  - `--remove-section core`, `GIT_CONFIG_*` and `env --unset=` blocked.
  - The tamper check reads only the parsed command, so messages and searches can mention it.
  - Credential URLs and webhooks are caught while plain URLs pass.
  - `$PR`-style API merges blocked.
- **Tests:** 47 commit-guard, 23 merge-guard and 9 git-hook cases, all correct.
- **Risks documented** in `CLAUDE.md` ("Guards are a soft gate, not a hard one"), with a table of which layers are hard and which are soft. Also in the README and in each guard's header:
  - one GitHub identity
  - pattern matching can't be complete
  - the guards run where the agent runs
  - they catch mistakes, not intent
- **The rule that makes a soft gate workable:** Claude Code treats every guard as a hard rule and stops to ask Matt when one blocks legitimate work, rather than looking for a way round it.

### Round 4: fresh re-check of the soft-gate fixes
A fresh reviewer (briefed with `git diff 8a345a5...a39eea7` and the commit message only) returned **approve with fixes** and called the soft-gate write-up "accurate and clear". Its findings, as reported:

| Severity | Finding |
|---|---|
| medium | `GIT_CONFIG_*` injection is **still open from PowerShell** (`$env:GIT_CONFIG_COUNT=…`). **This corrects the round-3 claim above that it was closed.** |
| medium | The merge guard's new API checks read raw text, so a commit message or heredoc *mentioning* them is blocked. It blocked the reviewer's own test |
| medium | A read-only GraphQL query for `baseRefName` (the way to confirm a PR targets `dev`) is blocked |
| low | Quoted marker tampering (`env 'CLAUDECODE=' git push`) isn't caught. Not a regression |
| low | `--field=base=main` (the `=` form) isn't caught, and re-targeting *at `dev`* is wrongly blocked |
| low | Dropping `URL`/`URI` from the name exclusions flags harmless values like `AUTH_TOKEN_URL=/connect/token` |
| note | The test counts in this log can't be checked, because the test files aren't committed |

**Round 5 (Matt: "fix all that is worth fixing"):**
- **All 6 findings and the note fixed:**
  - The PowerShell `GIT_CONFIG_*` gap is closed.
  - The merge guard checks only real `gh` invocations.
  - Read-only queries and re-targeting at `dev` are allowed.
  - Quoted marker tampering and the `--field=` form are caught.
  - The URL-name exclusions are restored.
- **Tests are now committed** in `.claude/hooks/tests/` and run in CI: 90 tests covering the guards, git hooks and secret scan. The guards were restructured so their logic is testable without GitHub, using a fake PR-base lookup rather than an override an agent could abuse.
- **Two things Claude found while doing it:**
  - **Possible silent skip:** the restructure could have made a guard skip its checks whenever the hook path was spelt differently. Claude checked 4 spellings and a live probe, and made the comparison case-insensitive.
  - **A guard that can't start fails open.** Guards now block on their own internal errors, and the case they can't cover is documented.
- **Known gaps listed in `CLAUDE.md`** as accepted rather than chased.
- **CI caught Claude.** The new credential-URL rule failed the PR's required `secret-scan` check on a line in this log. The line quoted an example URL with a password in it, and had been committed before the rule existed, so the local hook never scanned it. The line was rephrased. This is the backstop working as designed.
- **Claude's mistake, caught by the classifier.** Claude's fix attempt included a needless temporary branch deleted with `git branch -D`, which Matt's global rules forbid. The permission classifier blocked it, and Claude redid the fix in the simple form.

**Final bounded re-check.** Scoped to false positives, fail-open paths and test correctness, as agreed. The fresh reviewer returned **approve with fixes**:

| Severity | Finding | Fixed |
|---|---|---|
| medium | Heredoc bodies (`cat > f <<'EOF'`, `git commit -F - <<EOF`, `gh pr create --body-file -`) were checked as commands. The reviewer's own probe script was blocked | Bodies treated as data unless piped into a shell (`bash <<EOF`) |
| medium | The tests never ran a guard as a script, so a guard silently allowing everything would still pass CI | Subprocess tests check the stdin input and exit-code contract, including other path spellings |
| low | A hung `gh` lookup could outlast the hook timeout, and a timed-out hook lets the command run | 20 s timeout, which makes the merge blocked |
| low | Read-only `GET …/pulls/N/merge` was blocked | Blocked only for `PUT`/`POST` or when fields are sent |

**103 tests pass** locally and in CI. **Where the review loop stopped:** these last fixes are verified by the tests only, not by another fresh review. That was Matt's choice for a soft gate ("fix all that is worth fixing"), with the loop bounded in advance. Not done: pinning the CI Node version. The `setup-node` release was under two weeks old, so CI uses the runner's preinstalled Node.

**Lesson:** by round 4 the findings have shifted from bypasses to **false positives that block legitimate work**. For a soft gate, those matter more, because a guard that gets in the way invites working round it. The note about uncommitted tests is fair: evidence should be re-runnable, not just claimed.

## Guardrails that held
- **Permission classifier:** blocked Claude from downloading and running a validator binary locally. Claude didn't work around it; validation moved to CI, where it passed.
- **Git rules:** every change after the first commit went through a PR; PR #1 is left for Matt to merge. The one direct push to `main` was the new repo's first commit, and the repo deletion was Matt's explicit instruction.
- **Claude-only:** started with `claude-direct`; no subagent was routed to a non-Claude model.

## Model choices
| Task | Model | Why |
|---|---|---|
| Orchestration, setup work, hooks, agent and skill definitions | Opus 5.5, medium (main session, inline) | About 30 small files whose design lived in this conversation; a brief to a subagent would have lost that context |
| Pre-completion review of the hooks work | Advisor (stronger reviewer model), 1 call | Caught 3 issues that the self-tests didn't |
| Sanity review of PR #1 | `fullstack-developer` subagent, Opus medium | Fresh eyes not anchored on Claude's own view; cheapest reviewer that covers config, hooks and deployment |

## Token usage
From `/cost` at the end of the session: **1h 35m elapsed, 16m 43s of API time**, 1,184 lines added and 35 removed (config, scripts and docs; no application code yet).

| Model | What it did | Input | Output | Cache read | Cache write |
|---|---|---|---|---|---|
| `claude-opus-5-5` | Main session (orchestration, all setup work, this log) plus the `fullstack-developer` review subagent | 1.8k | 102.2k | 8.2M | 244.7k |
| `claude-fable-5-2` | 1 advisor review before declaring the hooks work done | 92.9k | 6.3k | 0 | 0 |
| `claude-haiku-5-5` | Claude Code's own background calls (no Haiku work was delegated) | 4.7k | 448 | 0 | 0 |

Main-session prompt cache: 70 requests, 98% of input tokens from cache, no misses.

From the transcripts, the Opus figures split roughly as: **main session** 83.5k output, 6.85M cache read and 162k cache write; **review subagent** (9 requests) 14.8k output, 468k cache read and 76k cache write.

**What the numbers teach:**
- **Context discipline held again.** 98% of the main session's input came from the prompt cache with no misses, the same as the ideation session.
- **The advisor doesn't use the cache.** One call resent the whole transcript (92.9k input tokens). That's worth it before calling work done (it caught 3 issues), but not as a routine check.
- **The review was cheap for what it found.** About 15k output tokens and 2m 23s produced 3 real medium-severity findings. A full `deep-review` (up to 8 agents, two of them at xhigh effort) would have cost several times more; it's worth saving for application code.
- **Output is the cost to watch:** 83.5k output tokens for about 30 small files is mostly config and documentation written in full. Brief agent prompts and short reports keep it down.
- **Claude-only confirmed:** `/cost` lists only Claude models (Opus, Fable, Haiku), unlike the ideation session's gateway aliases.

## What I'd change next time
- **Check the kube context before the first `kubectl` command**, not after: here it was only safe because the cluster was unreachable and the command was a dry run.
- **Write the sensitive-file rule before the first push**, not after: the repo had to be deleted and recreated to clean its history.
- **Prefer the Edit tool over long `sed` one-liners for config edits.** Two failed `sed` commands each cost a round trip.
- **Test detection rules against the repo's own files**, not only invented samples: the reviewer's password findings came from the formats in `compose.yaml` and `secret.example.yaml`.
- **Don't write claims ahead of the code**: the README described CI jobs that don't exist yet. Mark them "planned" until they do.
