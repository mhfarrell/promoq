---
name: deep-review
description: Multi-agent deep code review. First pass runs UI, tester and full-stack reviewers in parallel (several of each for large changes), second pass is the senior contrarian challenging every finding, and the team lead makes the final call. Use for large, risky or pre-merge changes; use specialist-review for small ones.
argument-hint: "[base..head | branch | PR number | commit SHA]  (default: current branch vs main)"
---

# Deep review

Three passes, run in order. Use the Agent tool for every reviewer; model and effort come from each agent's definition unless stated below.

**Context-free rule:** every reviewer is a **fresh** agent, never a `fork`. Briefs contain only what this skill lists: the target, diff commands, file lists, a neutral one-line purpose from the PR or commit message, earlier passes' findings where stated, and the findings format. Never add your own reasoning, design rationale or what you already checked. Work is never validated in the context that produced it, and the orchestrator doesn't drop or downgrade findings; only the team lead's pass decides.

## 0. Resolve the target and size it
From `$ARGUMENTS`:
- empty: `git diff main...HEAD`, plus uncommitted changes (`git diff HEAD`) if there are any
- `base..head`: `git diff base...head`
- a branch name: `git diff main...<branch>`
- a number: `gh pr diff <n>` (and `gh pr view <n>` for the description)
- a commit SHA: `git show <sha>`

Run the same range with `--numstat` and classify files:
- **UI**: `*.razor`, `*.razor.cs`, `*.razor.css`, `*.html`, `*.css`, `tailwind.config.*`, `wwwroot/`, `Components/`, `Pages/`
- **Tests**: `tests/` (xUnit, Playwright NUnit, AI evaluation suite), `*Tests*/`
- **.NET**: `*.cs` (not `*.razor.cs`), `*.csproj`, `*.sln(x)`, `appsettings*.json`, `Migrations/` (excluding test projects)
- **Rest**: everything else (`deploy/` Docker and Kubernetes, `.github/workflows/`, scripts, `.claude/`, docs)

If the diff is empty, stop and say so.

## 1. First pass: specialists, in parallel
Split work into **slices** of about 400 changed lines or 12 files, keeping files from the same folder together:

| Reviewer | Gets | Count |
|---|---|---|
| `ui-developer` | UI files | one per UI slice; none if there are no UI files |
| `dotnet-developer` | .NET files | one per .NET slice; none if there are no .NET files |
| `fullstack-developer` | Rest files, plus the full file list so it can judge the change end to end | one per Rest slice; at least one |
| `tester` | the whole change, judged against the tests in it and the existing suite | one per ~800 changed lines of UI and .NET code (test, docs and Rest lines don't count); at least one |

Cap the first pass at **6 agents**. If the split would need more, make the slices bigger rather than adding agents, and tell the user the change is large enough to be worth splitting into smaller PRs.

Send every first-pass Agent call **in one message** so they run in parallel. Each brief contains:
- that it is in **review mode** and must not edit project files
- the git command for the full diff and the list of files in its slice (it may read outside the slice for context but reports only on its slice, except the tester)
- one line on what the change is for, if known
- the findings format below
- a findings file: an absolute path in **the orchestrator's** scratchpad (`<orchestrator scratchpad>/review-<target>-<reviewer>.md`). The reviewer writes its findings there verbatim, with each heading tagged `### <reviewer>-<n> [severity] …`; this is the only file it may write (its agent definition allows this one exception). It returns a summary of at most 5 lines, so the orchestrator doesn't re-type its findings

Concatenate the files into one findings file, then number the findings `F1, F2, …` in that order, keeping the reviewer tag on each, so later passes can cite them by `F#`.

## 2. Second pass: senior contrarian
One `senior-contrarian` agent (xhigh effort from its definition). Brief it with the git command for the full diff and **all** first-pass findings verbatim (point it at the concatenated findings file). Tell it to check each finding at the lines it cites, rather than re-reviewing the whole diff file by file, before looking for misses. It is read-only and returns its output inline; the orchestrator saves that output verbatim to a scratchpad file for the team lead. Ask it to:
1. mark each `F#` **confirmed**, **disputed** or **overstated**, with evidence
2. add missed findings as `C1, C2, …` in the findings format
3. give a one-paragraph view of the change as a whole

## 3. Final say: team lead
One `team-lead` agent with **`effort: "xhigh"`** (passed on the Agent call; its default is medium). Brief it with the diff command, all `F#` findings, and the contrarian's full output. It decides **accept / defer / reject** for every `F#` and `C#` with one line each, and gives the overall verdict (**approve**, **approve with fixes** or **block**) and an ordered fix list. It returns its output inline; save it verbatim to a scratchpad file at once, because step 4 records it in full.

## 4. Record and report
Write the review to `docs/evidence/reviews/YYYY-MM-DD-<target>.md` (create the folder if needed), because review evidence is one of the assessment criteria:
- target, diff size, and the reviewers run (agent, model, effort, count)
- the team lead's output verbatim: verdict, every ruling and the ordered fix list
- accepted findings in full; deferred and rejected ones with the team lead's one-line reason
- the contrarian's disputes that changed the outcome

Then show the user the verdict, the accepted findings (most severe first) and the file path. Don't apply fixes unless the user asks; when they do, route each fix to a fresh agent of the matching specialist type, briefed with the fix list (the evidence file's, or a re-check's findings) (resuming the author re-reads its whole build context on every call), then run **one** re-check of the fixes by a fresh reviewer, scoped to the fix commits (`<before-fix>..<fix>`):
- **Fixes under about 600 changed lines:** use one fresh area agent per area the fixes touch (`ui-developer`, `dotnet-developer`, `tester`, `fullstack-developer`), all launched in one message.
  - Brief each as in `specialist-review` step 3, plus its area's file list.
  - Don't run the contrarian or team lead, unless a reviewer reports a critical, high or behaviour-changing medium. Then send only those findings to a fresh `senior-contrarian` and the `team-lead` (`effort: "xhigh"`), in the same round.
- **Fixes of about 600 changed lines or more:** a `deep-review` limited to the fix commits, whatever the number of areas.

The reviewers may read surrounding code but report only on the fixes. Their severity labels decide; for escalated findings, or in a `deep-review` re-check, the team lead has the final call. Findings that aren't critical, high or a behaviour-changing medium are fixed, covered by a test where one applies and recorded in the PR or evidence log, with no further round. Only a critical or high finding, or a medium the reviewer says changes behaviour, justifies another round, and only after asking the user (see the review-cycle cap in `CLAUDE.md`).

## Findings format (give this to every reviewer)
```
### [critical|high|medium|low] path/to/file:line: short title
- Problem: what is wrong
- Failure scenario: concrete input or state, and what goes wrong
- Fix: the smallest change that fixes it
- Confidence: high | medium | low
- Changes behaviour: yes | no (medium only; a medium without it counts as yes)
```
`line` is the line in the file on the reviewed branch, never an offset into the diff output. Severity guide: **critical** = security hole, data loss or app down; **high** = wrong behaviour users will hit; **medium** = edge-case bug or missing test for changed behaviour; **low** = maintainability with a real cost. No style nits. No findings is a valid result.
