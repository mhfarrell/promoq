---
name: security-audit
description: Security pass for ProMoq. Runs the automated scans (vulnerable NuGet and npm packages, secret scan), then a fresh, context-free reviewer works through ProMoq's threat checklist; high and critical findings are challenged by the senior contrarian. Writes docs/evidence/security/. Use before merging risky changes (uploads, prompts, raw SQL, config, Docker, CI) and before a release.
argument-hint: "[full | commit SHA | base..head | branch | PR number]  (default: full)"
---

# Security audit

Named `security-audit` because `/security-review` is a built-in command. That built-in reviews the pending diff only; this skill adds dependency and secret scans, a checklist specific to ProMoq, and an evidence record.

## 1. Resolve the target
From `$ARGUMENTS`:
- empty or `full`: the whole repository at `HEAD`
- a commit SHA: `git show <sha>`
- `base..head`: `git diff base...head`
- a branch name: `git diff dev...<branch>`
- a number: `gh pr diff <n>`

Record the target and `git rev-parse --short HEAD` for the report.

## 2. Automated scans (run them yourself, once each)
These are mechanical, so the orchestrator runs them; keep each output for the report.
1. **NuGet:** `dotnet list ProMoq.slnx package --vulnerable --include-transitive`. Note which project each hit is in (app or test-only) and which direct reference brings in a transitive one (`dotnet nuget why <project> <package>`).
2. **npm** (Tailwind build tooling): `npm audit` in `src/ProMoq.Web`.
3. **Secrets:** `node .claude/hooks/secret-scan.mjs --range <range>` for any non-full target, with the range matching step 1: `dev...<branch>` for a branch, `base...head` for a range, `<sha>^...<sha>` for a commit, and for a PR number `origin/<baseRefName>...origin/<headRefName>` (names from `gh pr view <n> --json baseRefName,headRefName`, after `git fetch`). An empty range is reported as "skipped: empty range", never as passed. For `full`, also scan the tracked files: `git grep -nIE "(sk-ant-[A-Za-z0-9_-]{20,}|\bpa-[A-Za-z0-9_-]{20,}|AKIA[0-9A-Z]{16}|ghp_[A-Za-z0-9]{30,}|-----BEGIN [A-Z ]*PRIVATE KEY)"` and check `git check-ignore -v .env Private/` still reports both ignored.
4. **Outdated packages** (informational): `dotnet list ProMoq.slnx package --outdated`.

A scan that can't run (no network, no SDK) is reported as **skipped, with the reason**, never as passed.

## 3. Reviewer (context-free)
Launch a **fresh** `fullstack-developer` (never a `fork`) with `model: "opus"` and `effort: "xhigh"` (security work is in the xhigh tier). The brief contains **only**:
- that it is in **review mode** and must not edit files
- the target: the diff command from step 1, or "the whole repository at `<sha>`"
- for a non-full target, the working tree must be at the target's head: check it out, or create a worktree per CLAUDE.md's Branching section and pass its path
- that it may read files outside the diff to check the checklist, but reports only on code the target adds or changes (plus a short "pre-existing" note for anything serious it sees elsewhere)
- the checklist below
- the findings format below

Don't include the scan results, your reasoning, or which areas you think are safe.

### Checklist (give this to the agent)
Report only what you can point to in the code. For each area, say "checked, no finding" or give findings.
1. **Uploads:** file type checked by content, not name; size and page limits enforced before the file is fully read; malformed or hostile PDFs (deep nesting, huge pages, decompression bombs) can't take the process down; file names are never used as paths.
2. **Prompt injection:** passage text only reaches Claude inside data blocks, never as instructions; model output is parsed against a schema and cited passage IDs are checked against the passages sent; nothing the model returns is executed or rendered as HTML.
3. **Injection into the UI and SQL:** no `MarkupString` or raw HTML built from user or model text; all SQL is parameterised (look closely at any raw SQL for pgvector searches); EF `FromSqlRaw` and `ExecuteSqlRaw` take no interpolated values.
4. **Secrets and config:** API keys only from configuration or environment; never logged, never sent to the browser, never in exception text; `.env` and `Private/` are gitignored; `.env.example` holds placeholders only.
5. **Logging:** no API keys, document text or model output in logs; provider errors log the error type and message only.
6. **Denial of service:** upload, batch and page limits; one document processed at a time; SignalR message size; rate-limit handling that can't retry forever.
7. **HTTP and hosting:** antiforgery on forms, HTTPS and HSTS settings, ProblemDetails errors with no stack traces outside Development, the app bound to `127.0.0.1` in Compose, the database not exposed outside Docker.
8. **Containers:** the image runs as a non-root user, has a minimal base and no build tools or secrets in the final stage; health checks don't need extra packages.
9. **CI and repo:** workflow `permissions` are least-privilege; no `pull_request_target` running untrusted code; third-party actions are pinned; the secret-scan job is required.
10. **Data and licensing:** demo and test documents are licensed for LLM use (Gray's 1918 or Wikipedia, not OpenStax); no third-party personal data is committed.

### Findings format (give this to the agent)
```
### [critical|high|medium|low] path/to/file:line: short title
- Area: checklist number
- Problem: what is wrong
- Exploit or failure scenario: concrete input or state, and what an attacker or a bad file achieves
- Fix: the smallest change that fixes it
- Confidence: high | medium | low
```
`line` is the line on the reviewed branch, never an offset into the diff. End with `Verdict: no findings | fix before merge | fix soon`, the checklist areas it couldn't check and why, and at most 3 lines of notes.

## 4. Challenge
Send only the **critical and high** findings (reviewer and scans) to a fresh `senior-contrarian` with `effort: "xhigh"`. It confirms, downgrades or rejects each one with a reason, and adds any it thinks were missed. Lower findings aren't challenged. Severity is the reviewer's label unless the contrarian changes it; this skill has no team-lead pass, so any dispute between the reviewer and the contrarian goes to Matt.

## 5. Report and record
Report every finding **verbatim**, most severe first, plus the scan results; don't drop or downgrade any yourself. Write `docs/evidence/security/YYYY-MM-DD-<target>.md` with `<target>` sanitised: `full`, `pr<n>`, the short SHA, or the branch name with `/` replaced by `-` (for a range, `<base-sha>-<head-sha>` as short SHAs). The file holds:
- the target, the commit, the date, and the agents with their models and efforts
- each scan: the command, the result (or "skipped: reason"), and for dependency hits the advisory, the severity and whether it ships in the app image or is test-only
- the reviewer's findings and checklist coverage, then the contrarian's rulings
- the outcome: fixed (commit), accepted (by Matt, with the reason) or open

Don't fix anything unless the user asks. Fixes follow the review-cycle cap in `CLAUDE.md`: a fresh specialist applies them, and one fresh re-check covers the fix commits.
