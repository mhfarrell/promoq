---
name: specialist-review
description: Normal code review by the one area specialist for the change (UI, .NET, tests or full-stack). Use for small checks, a single commit, staged changes or a small branch. For large or risky changes use deep-review instead.
argument-hint: "[commit SHA | base..head | branch | PR number]  (default: staged, else uncommitted changes)"
---

# Specialist review

One reviewer, chosen by the area the change touches. Cheap and quick; meant for single commits and small diffs.

## 1. Resolve the target
From `$ARGUMENTS`:
- empty: staged changes (`git diff --cached`); if nothing is staged, uncommitted changes (`git diff HEAD`)
- a commit SHA: `git show <sha>`
- `base..head`: `git diff base...head`
- a branch name: `git diff main...<branch>`
- a number: `gh pr diff <n>`

Get the size with the same range and `--numstat`. If the change is over about 400 changed lines or 15 files, tell the user and suggest `deep-review`, but continue if they asked for this one. A re-check of fixes under about 600 changed lines is exempt: follow the re-check rule in step 4.

## 2. Pick the specialist
Classify each changed file, then weight by changed lines:

| Area | Files | Agent |
|---|---|---|
| UI | `*.razor`, `*.razor.cs`, `*.razor.css`, `*.html`, `*.css`, `tailwind.config.*`, `wwwroot/`, `Components/`, `Pages/` | `ui-developer` |
| .NET | `*.cs` (not `*.razor.cs`), `*.csproj`, `*.sln(x)`, `appsettings*.json`, `Migrations/` (excluding test projects) | `dotnet-developer` |
| Tests | `tests/` (xUnit, Playwright NUnit, AI evaluation suite), `*Tests*/` | `tester` |
| Other | `deploy/` (Dockerfiles, Kubernetes), `.github/workflows/`, scripts, `.claude/`, docs | `fullstack-developer` |

If one area has at least 70% of the changed lines, use its agent. Otherwise use `fullstack-developer`. Tell the user which reviewer you picked and why in one line. For a re-check of review fixes, skip the 70% rule: launch one agent per area touched, classified with this table, as in step 4.

## 3. Run the review (context-free)
Launch the one agent as a **fresh** agent, never a `fork` (model and effort come from its definition). The reviewer must not share the author's context, so the brief contains **only**:
- that it is in **review mode** and must not edit files
- the exact git command for the diff, so it reads the change itself
- one neutral line on what the change is for, taken from the PR description or commit message
- the findings format below

Don't include your reasoning, design rationale, what you already tested, or which areas you think are fine. The reviewer reads `CLAUDE.md` and the code itself.

## 4. Report
Report every finding **verbatim**, most severe first, plus anything the agent flagged as out of scope. You may try to reproduce a finding and mark it "reproduced" or "not reproduced", but **don't drop or downgrade any**: that would be validating your own work in your own context. If you disagree with a finding, say so on a separate line and offer to send it to a fresh `senior-contrarian`. Don't fix anything unless the user asks. Fixes go to a fresh agent of the matching specialist type, briefed with the findings (not the resumed author, which re-reads its whole build context on every call). After fixes, run **one** re-check with a fresh reviewer, scoped to the fix commits (`git diff <before-fix> <fix>`), not your own tests. If the fixes touch several areas and total under about 600 changed lines, run one fresh area agent per area, in parallel, each briefed as in step 3 plus its area's file list. Fixes of about 600 changed lines or more get a `deep-review` limited to the fix commits. Escalate only a critical, high or behaviour-changing medium to a fresh `senior-contrarian` and the `team-lead` (`effort: "xhigh"`). See the review-cycle cap in `CLAUDE.md`. The reviewer may read surrounding code but reports only on the fixes, and its severity labels decide, except for escalated findings or a `deep-review` re-check, where the team lead has the final call. Fix any finding that isn't critical, high or a behaviour-changing medium, cover it with a test where one applies and record it in the PR or evidence log; don't start another round. Only a critical or high finding, or a medium the reviewer says changes behaviour, justifies another round, and only after asking the user (see the review-cycle cap in `CLAUDE.md`).

## Findings format (give this to the agent)
```
### [critical|high|medium|low] path/to/file:line: short title
- Problem: what is wrong
- Failure scenario: concrete input or state, and what goes wrong
- Fix: the smallest change that fixes it
- Confidence: high | medium | low
- Changes behaviour: yes | no (medium only; a medium without it counts as yes)
```
`line` is the line in the file on the reviewed branch, never an offset into the diff output. End with `Verdict: approve | approve with fixes | needs changes` and at most 3 lines of non-blocking notes. No findings is a valid result.
