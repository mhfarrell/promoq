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

Get the size with the same range and `--numstat`. If the change is over about 400 changed lines or 15 files, tell the user and suggest `deep-review`, but continue if they asked for this one.

## 2. Pick the specialist
Classify each changed file, then weight by changed lines:

| Area | Files | Agent |
|---|---|---|
| UI | `*.razor`, `*.razor.cs`, `*.razor.css`, `*.html`, `*.css`, `tailwind.config.*`, `wwwroot/`, `Components/`, `Pages/` | `ui-developer` |
| .NET | `*.cs` (not `*.razor.cs`), `*.csproj`, `*.sln(x)`, `appsettings*.json`, `Migrations/` (excluding test projects) | `dotnet-developer` |
| Tests | `tests/` (xUnit, Playwright NUnit, `tests/api/` Postman collections), `*Tests*/` | `tester` |
| Other | `deploy/` (Dockerfiles, Kubernetes), `.github/workflows/`, scripts, `.claude/`, docs | `fullstack-developer` |

If one area has at least 70% of the changed lines, use its agent. Otherwise use `fullstack-developer`. Tell the user which reviewer you picked and why in one line.

## 3. Run the review
Launch the one agent (model and effort come from its definition). Brief it with:
- that it is in **review mode** and must not edit files
- the exact git command for the diff, so it reads the change itself
- one line on what the change is for, if known
- the findings format below

## 4. Report
Check each finding against the code yourself: drop anything you can show is wrong and say so. Then report the findings, most severe first, plus anything the agent flagged as out of scope. Don't fix anything unless the user asks.

## Findings format (give this to the agent)
```
### [critical|high|medium|low] path/to/file:line: short title
- Problem: what is wrong
- Failure scenario: concrete input or state, and what goes wrong
- Fix: the smallest change that fixes it
- Confidence: high | medium | low
```
End with `Verdict: approve | approve with fixes | needs changes` and at most 3 lines of non-blocking notes. No findings is a valid result.
