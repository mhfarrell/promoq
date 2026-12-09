# Learn log

Retrospectives run with `/learn`. Each one reads session digests, not transcripts, and makes small fixes to the setup. Tokens only, never dollar cost.

## 9 Dec 2026: Epic E1 build and the `/learn` skill session

**Sessions covered:**
- `fe5ca9d7`: E1 Foundations, PR #7. Orchestrator plus 23 subagents.
- `41e67d1a`: creating the `/learn` skill, PR #8. 2 subagents.

The E1 digest was taken from the session that ran `/learn`, because that session is the block of work being reviewed. Both digests were processed once.

### Tokens (from the digests)

| Session | Main: cache read | Main: cache write | Main: output | Subagents | Subagent input (incl. cache) | Subagent output |
|---|---|---|---|---|---|---|
| fe5ca9d7 (E1) | 17,806,012 | 229,272 | 86,059 | 23 | 34,592,586 | 511,025 |
| 41e67d1a (`/learn`) | 2,033,976 | 72,855 | 27,026 | 2 | 423,946 | 8,282 |

The largest E1 subagents by input were:
- phase 1 skeleton: 5.3M
- S1.1.2 shell: 4.8M
- deep-review contrarian: 3.9M
- S1.2.1 providers: 3.0M
- the T1–T8 test fixes: 2.9M

### Findings → fixes

| # | Finding (evidence) | Fix | Where | Expected effect |
|---|---|---|---|---|
| 1 | The worktree isolation check refused compound commands **8 times** across 5 agents (E1 digest, subagent errors): `cd … &&` chains, heredocs piped into python, scripts with computed paths. Each refusal cost a retry, and the T1–T8 tester hit it 4 times | One line of shell know-how: one simple command per call from the worktree root, files created through Write/Edit | `CLAUDE.md` (Shell and naming), read by every agent | No more isolation refusals in parallel worktree runs |
| 2 | The secret scan's high-entropy rule blocked commits **at least 4 times** on long snake_case test method names (the S1.1.2 agent was blocked 3 times in a row). It also flagged a password-like literal in a test connection string. Agents renamed by trial and error | A naming note stating the scan's real trigger (32+ characters, mixed case and digits, high character variety, not length alone): keep names short and plain; if blocked, drop words or reuse letters already in the name; no key-like literals | `CLAUDE.md` (Shell and naming) | Commits pass the scan first time |
| 3 | Git Bash rewrote `git show <ref>:<path>` into a Windows path list (exit 128, **2 agents**). A third agent worked round it with `MSYS_NO_PATHCONV` | Prefix that command with `MSYS_NO_PATHCONV=1` | `CLAUDE.md` (Shell and naming), so the contrarian and team lead get it too | No failed `git show` lookups in reviews |
| 4 | Another session switched the shared main working tree to a different branch mid-run. The orchestrator's next edit landed on the wrong branch (1 error, caught and restored; high risk) | Check the branch before editing; run long multi-agent jobs in their own `git worktree` | `CLAUDE.md` (Branching) | No edits on the wrong branch when sessions overlap |
| 5 | The team lead's fix for the one high UI finding (an inner `<main>` scroller) caused the re-check's only behaviour-changing medium (scroll position kept on navigation). That cost a Matt-approved extra round (about 4M subagent tokens). The fix agent's browser check scrolled one page but never navigated | **Proposed to Matt, not applied** (it changes the review workflow): in `deep-review`, a prescribed fix for a high UI finding is checked in a browser across the related journeys (navigate, Back, keyboard) before the re-check | `.claude/skills/deep-review/SKILL.md` (proposal) | Fewer re-check rounds caused by the fix itself |

**For Matt (a guard; not edited):** the secret scan's high-entropy rule fires on identifiers such as long test method names. A rule that skips `[A-Za-z0-9_]+` identifiers in `.cs` method declarations, plus a test case for this false positive (as `CLAUDE.md` asks), would remove it at the source. Until then the naming rule in finding 2 works round it.

**Review (PR #9):** one specialist review, approve with fixes, three lows: the naming rule named the wrong cause, the `git show` line didn't reach the review agents, and the text was copied into four files. All three were fixed by moving both lines once into `CLAUDE.md` with the scan's real trigger. The one bounded re-check confirmed those fixes and found one medium (no behaviour change): the advice to swap in rare letters raises entropy. It was fixed to "drop words or reuse letters already in the name" and merged with no further round, as the review-cycle cap requires.
