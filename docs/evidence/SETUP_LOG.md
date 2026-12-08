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
| xUnit and NUnit together | Two frameworks invite "why?"; Playwright for .NET also supports xUnit | Open: Matt to decide |
| FluentAssertions | Version 8 needs a paid licence for commercial use; pin v7 or use the AwesomeAssertions fork | Open: Matt to decide |
| Postman | Overlaps the xUnit integration tests | Kept, repositioned as a smoke test against the deployed app, and disclosed as a non-Claude tool |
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
