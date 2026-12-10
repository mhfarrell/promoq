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

## 9 Dec 2026: E2 Study material

**Sessions covered:** `efb5fc59` (the E2 block: build, deep review, fix round, capped re-check, merge of PR #11). This digest was the current session's, included because the block had finished. `41e67d1a` (a resumed copy of a digest already processed; nothing new except one 6-minute turn), `4887e5b1` (three one-off errors with no repeat: an `ls` exit code, a Docker check, a GitHub 503) and `6a7fe7c5` (empty) gave nothing to act on.

| Session | Main: API calls | Main: cache read | Main: output | Subagents | Subagent input incl. cache | Subagent output |
|---|---|---|---|---|---|---|
| `efb5fc59` (E2) | 100 | 17.3M | 96.5k | 22 | 53.2M | 536.5k |

| # | Finding (evidence) | Fix | File | Expected effect |
|---|---|---|---|---|
| 1 | The Agent tool's worktree isolation based both build agents on an old commit. Two launches (0.4M tokens) were wasted, then the worktrees were created by hand (`efb5fc59`: 2 aborted agents, each erroring at its HEAD check) | Create worktrees by hand, pass the path, have the agent confirm HEAD, never `git add -A` at the root | `CLAUDE.md` (Branching) | No wasted parallel launches |
| 2 | One backend agent did the whole ingestion pipeline: 161 tool calls and 28.3M input tokens, about half the session's subagent input (`efb5fc59`) | Split build work to one feature per agent (about 50 tool calls or fewer) | `CLAUDE.md` (Agent team) | Large cut in build-agent input tokens |
| 3 | Git Bash turned a `/c/…` argument into `C:\c\…` for a .NET probe program, a trial-and-error error in the backend agent (`efb5fc59`) | Pass `C:/…` paths to native programs | `CLAUDE.md` (Shell and naming) | Fewer path errors |
| 4 | CLAUDE.md said CI runs build and test, so reviewers set a merge condition ("ubuntu test job green") that couldn't be met: CI has no .NET job (`efb5fc59`, merge step) | State what CI runs today, and how to prove Linux behaviour (the SDK container) | `CLAUDE.md` (Tech stack: Delivery) | No false merge conditions; no detour |
| 5 | The orchestrator re-typed about 30 review findings into scratch files in 8 appends, and the two contrarian passes read 3.5M and 2.3M tokens re-reviewing whole diffs (`efb5fc59`) | Reviewers write findings to a scratchpad file and return a summary of at most 5 lines; the contrarian checks each finding at the lines it cites before looking for misses | `.claude/skills/deep-review/SKILL.md` | Less main-session output; smaller contrarian input |

**Proposed to Matt, not applied (review rules):** the re-check of about 450 fix lines ran as a full `deep-review` (4 reviewers, the contrarian and the team lead, about 5.7M tokens) because the fixes spanned several areas. For fix sets under about 500 lines, one `specialist-review` per area, without the contrarian and team-lead passes, would likely be enough.

**For Matt (out of scope for /learn):** add a .NET build and test job to CI (E6).

The memory note on the worktree base was removed, because `CLAUDE.md` now records it.

**Review (PR #12):** one specialist review (fullstack), approve with fixes. Findings and fixes:
- **Medium, changes behaviour:** the skill told reviewers and the read-only contrarian to write files their definitions forbid. Fix: reviewer definitions gain a single exception for the findings file the brief names, the brief says "must not edit project files", and the contrarian stays read-only and returns its output inline for the orchestrator to save.
- **Low:** the scratchpad was ambiguous. Fix: "the orchestrator's scratchpad, absolute path".
- **Low:** concatenated findings weren't numbered. Fix: reviewer-tagged headings, then the orchestrator numbers `F#`.
- **Low:** `.claude/worktrees/` wasn't ignored. Fix: added to `.gitignore`, and the `git add -A` caveat dropped.
- **Low:** the CI line was inaccurate (`deploy-config` is path-filtered) and would go stale. Fix: reworded, with a note in BACKLOG E6 to update it when the .NET job lands.

One bounded re-check of the fix commit follows.

## 9 Dec 2026: E3 Question generation

**Sessions covered:**
- `2adcd778` (the E3 block: contracts, 4 build agents, deep review, fixes, a capped re-check, the merge of PR #13). It is the current session's digest, included because the block had finished.
- `efb5fc59` (a resumed copy). The only new part is the PR #12 review and re-check, already recorded above: +18 main calls, +5.4M cache read, and 2 subagents (0.5M input). Nothing new to act on.

| Session | Main: API calls | Main: cache read | Main: output | Subagents | Subagent input incl. cache | Subagent output |
|---|---|---|---|---|---|---|
| `2adcd778` (E3) | 119 | 25.4M | 86.5k | 23 | 52.4M | 539.8k |

Where the subagent input went:
- **Build:** the Claude client 17.0M (137 calls), the pipeline 6.9M (88), retrieval 1.5M, the UI 2.5M.
- **Deep review and re-check:** 16.7M, of which the re-check of about 570 fix lines was 7.1M.
- **Fixes:** 7.7M.

| # | Finding (evidence) | Fix | File | Expected effect |
|---|---|---|---|---|
| 1 | One agent built the Claude SDK client *and* its DI wiring, config, README, k8s and BACKLOG edits: 137 calls and 17.0M input, a third of all subagent input. It included SDK package discovery errors (`2adcd778`) | An SDK integration is its own feature: the client and its mocked-handler tests go to one agent; wiring, config and docs go to another | `CLAUDE.md` (Agent team) | Build agents near the ~50-call guide; about half the input on the next provider integration |
| 2 | A shared limit (question length caps) went to the Claude-client agent by message after launch. The message arrived after the agent finished, so the agent re-ran (+16 calls), and the constants ended up duplicated across two files until the orchestrator merged them (`2adcd778`) | Shared constants and message text go in the contracts commit before launch, never in a later message | `CLAUDE.md` (Agent team) | No re-runs and no duplicated constants |
| 3 | The secret scan blocked commits 3 times on test method names (2 agents), and once on a generated EF migration ID (main), despite the naming line (`2adcd778`) | State the deterministic rule from the scan's regex: tokens under 32 characters can't trigger it, so keep test names below 32 and migration names to 16 characters or fewer | `CLAUDE.md` (Shell and naming) | Commits pass the scan first time |
| 4 | `dotnet ef migrations add` failed without a connection string, then `migrations remove` tried to reach a database and left a second migration stacked on the first. Recovery took 3 commands (`2adcd778`, main errors) | Document the design-time connection string, and that undoing an unapplied migration means deleting its files and restoring the snapshot | `CLAUDE.md` (Tech stack: Data) | No failed migration commands |

**Proposed to Matt, not applied (review rules).** The re-check of about 570 fix lines ran as a full `deep-review`: 4 reviewers, then the contrarian (3.1M, 41 calls), then the team lead. It cost 7.1M tokens and found 2 mediums, both downgraded to low, plus 4 lows. This is the second epic in a row with that pattern (see E2, above). For a fix set under about 600 lines, use one `specialist-review` per area that the fixes touch, and skip the contrarian and team-lead passes unless a reviewer reports a critical, high or behaviour-changing medium. Expected saving: about 4–5M tokens per re-check.

**For Matt (a guard; not edited):** the secret scan's high-entropy rule still fires on test names and EF migration IDs. Finding 3 works round it. Skipping identifier-shaped tokens in `.cs` files (method declarations and `[Migration("…")]`), with test cases, would remove it at the source.

**Review (PR #14):** one specialist review (fullstack), verdict approve with fixes. Two findings:
- **Medium, Changes behaviour no:** the undo recipe was wrong when the snapshot was already committed, or when the migration being undone was the first one. The suggested `migrations remove --offline` was **not reproduced**: the installed EF tools (10.0.3) have no such flag. Fix: restore the snapshot from the commit before that migration (`git restore --source=<commit>`).
- **Low:** the 32-character rule counts the whole token. Fix: the rule now mentions joining characters.

One bounded re-check of the fix commit follows.

**Re-check (PR #14):** approve, with one low. The restore recipe fails with a pathspec error when the migration being undone is the first one and was never committed, because the snapshot is untracked. Fix: delete the snapshot too when it isn't in that commit. No further round, under the review-cycle cap.

**Applied (Matt, 9 Dec 2026):** the lighter re-check rule proposed after E2 and E3. Fix sets under about 600 changed lines get one `specialist-review` per area. The contrarian and team lead run only for a critical, high or behaviour-changing medium. Updated in `CLAUDE.md` (review-cycle cap), `.claude/skills/deep-review/SKILL.md`, `.claude/skills/specialist-review/SKILL.md` and the review memory.

**Review (PR #15):** one specialist review (fullstack), approve with fixes. Findings and fixes:
- **Medium, changes behaviour:** "one `specialist-review` per area" couldn't be run, because the skill picks a single reviewer for the whole diff. Fix: one fresh area agent per area, briefed as in `specialist-review` step 3 plus its file list. Step 1's 400-line `deep-review` suggestion is now waived for these re-checks.
- **Low:** a fix set of 600 lines or more in a single area had no rule. Fix: 600 lines or more always gets a `deep-review` limited to the fix commits, whatever the number of areas.
- **Low:** `specialist-review` said its labels decide even for escalated findings. Fix: escalated findings get the team lead's final call (at `xhigh`).

One bounded re-check of the fix commit follows.

**Re-check (PR #15):** approve with fixes, two lows, both fixed with no further round under the cap.
- Step 2's single-reviewer pick still applied to multi-area re-checks. Step 2 now says to launch one agent per area, classified with its table.
- The final call in a `deep-review` re-check wasn't mentioned. It now says the team lead decides there too.

## 9 Dec 2026: E4 Taking the exam
Sessions covered:
- `7d50bd9b`, the E4 build, deep review, fixes and re-check (still live when this ran; E4 was finished).
- The rest of `2adcd778`: PRs #14–#16 and the C2 shuffle AC. An earlier run had already covered this session, so only the change since then is counted.

### Tokens (from the digests; tokens only)
| Session / phase | Agents | Input incl. cache | Output |
|---|---|---|---|
| `7d50bd9b` main session (105 API calls) | — | 17.8M (17.49M cache read, 0.30M cache write) | 63k |
| E4 build (backend 59 calls, UI 33) | 2 | 6.18M | 84k |
| E4 deep review: first pass | 6 | 3.85M | 51k |
| E4 deep review: contrarian, then team lead | 2 | 3.34M | 92k |
| E4 review fixes (page and tests, integration tests) | 2 | 3.06M | 34k |
| E4 re-check (lighter rule: UI, tests, docs) | 3 | 1.22M | 20k |
| E4 re-check fixes | 1 | 0.91M | 12k |
| **E4 subagents, total** | 16 | **18.55M** | 293k |
| `2adcd778` since the last run: main | — | +28.38M | +49k |
| `2adcd778` since the last run: subagents (PRs #14–#16 reviews, shuffle AC 2.86M) | 10 | 5.97M | 109k |

The lighter re-check rule worked. E4's re-check took 1.22M, against 5.7M (E2) and 7.1M (E3) for full deep-review re-checks. It still found three test-quality mediums and fixed them in one round.

### Findings → fixes
| # | Finding (evidence) | Fix | Where | Expected effect |
|---|---|---|---|---|
| 1 | Three E4 agents broke the worktree shell rule: two self-reported, and a tester's sed quoting failed (`7d50bd9b`). The rule is in `CLAUDE.md`, but no agent definition has it | One line in each building agent's definition | `ui-developer.md`, `tester.md`, `dotnet-developer.md`, `fullstack-developer.md` | No refused or broken shell calls in worktrees |
| 2 | The review-fix agent wrote bUnit ordering and once-only tests that relied on timing. The re-check flagged two as mediums and asked for a missing assertion, which cost an extra fix agent (0.91M, 28 calls) (`7d50bd9b`) | Hold tasks on `TaskCompletionSource`; no point-in-time `Times.Never`; revert the fix once to see each test fail | `ui-developer.md`, `tester.md` | Async page tests survive the re-check first time |
| 3 | The 360px smoke check cost about 15 main-session calls: a window resize that didn't apply, headless `--window-size` crops at about 500px that looked like a layout bug, and a cross-origin iframe blocked by `X-Frame-Options` (`7d50bd9b`) | Document the working method: a same-origin iframe, comparing `scrollWidth` with `clientWidth` | `ui-developer.md`, `fullstack-developer.md` | A one-call viewport check, and no false layout alarms |
| 4 | The team lead's ordered fix list was never saved, because it came back inline and step 4 only asked for the verdict and fix list. The advisor caught the gap after the merge (`7d50bd9b`) | Save the team lead's output verbatim at once, and record it in full. The PR #17 record was back-filled with the team lead's output, restored verbatim from the session | `deep-review/SKILL.md`, `reviews/2026-12-09-pr17-e4-take-exam.md` | Review evidence is complete without a follow-up PR |

### For Matt (not applied)
- **A guard blocked legitimate work.** A re-check reviewer set `core.hooksPath` in a throwaway scratch repo while reproducing a hook test, and `commit-guard` blocked it (`2adcd778`). The guard matches on command text, so it can't tell a scratch repo from this one. Consider exempting commands whose working directory is outside the project. The guard is unchanged here.
- **The backend build agent ran to 59 calls and 4.3M**, over the roughly 50-call guide, mainly on 16 Postgres concurrency tests. Next time a lock- or race-heavy service needs its race tests, give them to their own `tester` agent.

**Review (PR #18):** one specialist review (fullstack), approve with fixes. Two lows, both fixed with no further round:
- "Revert the fix once" didn't say how, and an agent might reach for `git restore` or `stash` and lose work. The rule now says to undo the fix temporarily with Edit and restore it with Edit, never git.
- The PR #17 back-fill was condensed although the new rule says verbatim. It is now the team lead's full output, restored verbatim from the session.

The reviewer's notes were also applied. The shell line now includes the computed-path and `MSYS_NO_PATHCONV` parts. The iframe check is marked as for layout only, because it opens its own circuit.

## 9 Dec 2026: E5 (results and source review)
**Sessions:**
- `880a8e02`: the E5 build, PR #19's deep review, the fixes and the re-check.
- `7d50bd9b`: a resume of the session covered in the previous run. Only its delta is counted.

### Tokens
| Work | Agents | Input incl. cache | Output |
|---|---|---|---|
| `880a8e02` main session (56 API calls) | — | 5.98M (5.86M cache read, 0.12M cache write) | 38k |
| E5 build (backend 33 calls, UI 45) | 2 | 4.67M | 48k |
| E5 deep review: first pass | 5 | 2.82M | 32k |
| E5 deep review: contrarian, then team lead | 2 | 2.44M | 61k |
| E5 review fixes (tests) | 1 | 0.80M | 7k |
| E5 re-check (one tester) | 1 | 0.53M | 4k |
| **E5 subagents, total** | 11 | **11.26M** | 152k |
| `7d50bd9b` since the last run: main | — | +1.59M | +8k |
| `7d50bd9b` since the last run: PR #18 specialist review | 1 | 0.20M | 3k |

E5 used 11.26M in subagents, against 18.55M for E4. Both build agents stayed under 50 calls. The contracts commit let the two branches merge with no conflicts, and there were no errors in any subagent.

### Findings → fixes
| # | Finding (evidence) | Fix | Where | Expected effect |
|---|---|---|---|---|
| 1 | Three first-pass reviewers raised the same gap: the host test only checked for a 200 from the results page. The contrarian and team lead then spent part of their passes narrowing it. The suggested `NotContain` on prose would also have passed vacuously, because of entity encoding (`880a8e02`: F3, F6, F11 and C2) | One line on asserting real-host page checks: a body marker, a `Contain` paired with each `NotContain`, and no entity-encoded text | `tester.md`, `dotnet-developer.md`, `fullstack-developer.md` | Page checks are right first time, with no review finding for them |
| 2 | Four of 11 findings cited diff offsets, not file lines. The contrarian had to remap them (`880a8e02`: F2, F8, F9, F10) | The findings format says `line` is the file line on the branch | `deep-review/SKILL.md`, `specialist-review/SKILL.md` | Later passes go straight to the code |
| 3 | `docker compose up` failed because another project holds host port 8080 (`880a8e02`) | Memory: run with `WEB_PORT=8090` | memory `project_local-port-8080-taken` | No failed start when Matt asks to run the app |

### For Matt (not applied: review rules)
- **Tester sizing in `deep-review`.** It counts all changed lines, so 680 lines of tests brought in a second tester. The two testers and the full-stack reviewer overlapped on F3/F6/F11, and the contrarian downgraded or rejected 4 of the 5 mediums. Consider sizing tester slices by production lines only (UI + .NET, about 620 here; docs excluded), which would have meant one tester and saved about 0.5M tokens. Unchanged here.

**Review (PR #20):** one specialist review (fullstack), approve with fixes. One low, fixed with no further round: the proposal gave the wrong line count for production code (about 620, not 680). The reviewer's note was also applied: the page-check rule now names in-page not-found and error states, so it doesn't discourage asserting a real 404 for an unmatched route.

**Applied after approval (Matt, 9 Dec 2026):** deep-review now sizes tester slices by UI and .NET lines only. Test, docs and Rest lines don't count (`deep-review/SKILL.md`).

## 10 Dec 2026: hardening round (PRs #23–#29)

Sessions covered:
- `4ea217ec`: this round. Its digest was written partway through the session, at 01:05; the session itself ran to merge.
- `1bf6d39d`: a short assessment chat with no subagents.
- `880a8e02`: a resume of the session covered in the previous run. Only its delta is counted.

### Tokens
| Work | Agents | Input incl. cache | Output |
|---|---|---|---|
| `4ea217ec` main session (155 API calls) | — | 28.76M (28.27M cache read, 0.50M cache write) | 108k |
| Builds: Voyage 429s (169 calls), deletion (152), UI results (129), UI mock flow (104), UI home (93), Claude errors (74) | 6 | 70.94M | 437k |
| Reviews: 2 deep reviews (first pass, contrarian and team lead each), 5 specialist reviews, 5 re-check reviewers | 22 | 18.81M | 315k |
| Review fix lists (fresh agents) | 3 | 4.80M | 35k |
| **`4ea217ec` subagents, total** | 31 | **94.56M** | 786k |
| `1bf6d39d` main | — | 1.56M | 10k |
| `880a8e02` since the last run: main | — | +16.0M | +38k |
| `880a8e02` since the last run: PR #20–#22 specialist reviews | 3 | 0.83M | 8k |

The builds took 75% of the subagent tokens. Every build agent went past the roughly 50-call guide in `CLAUDE.md`. The two biggest (Voyage, deletion) were also resumed for merges and fix lists, adding about 40M between them.

### Findings → fixes
| # | Finding (evidence) | Fix | Where | Expected effect |
|---|---|---|---|---|
| 1 | Two build authors were resumed to apply review fix lists and merges. Resuming re-reads a 20M-token context on every call: the Voyage agent reached 20.8M over 169 calls, and the deletion agent 19.9M over 152. A fresh agent given the PR #27 re-check lows used 1.4M, and a fresh fixer for the PR #29 list used 1.9M (`4ea217ec`) | Route fixes to a fresh specialist briefed with the fix list or findings | `deep-review/SKILL.md`, `specialist-review/SKILL.md` | Fix rounds cost about 2M rather than a resumed 20M context |
| 2 | Hand-made worktrees had no `node_modules`. Two agents found the folder missing before their first build. One built with `SkipTailwind=true` and then reported the served-CSS integration test as failing (`4ea217ec`, 4 instances). The build itself restores packages when they're missing | Note that the build restores `node_modules`, and never to skip Tailwind before the integration tests | `CLAUDE.md` Branching | No false served-CSS failures in new worktrees |
| 3 | Merges chained after the checks command failed twice with "required status check expected" (the checks hadn't registered yet). One merge chained with a PR edit was blocked by `branch-guard` (`4ea217ec`, 3 errors) | Document the merge sequence: `checks --watch` (rerun if empty), then `gh pr merge` as its own command | `CLAUDE.md` Branching | No failed merge attempts |
| 4 | PR #24's author ran only one integration class, which let a nav focus-style regression into `dev`. It surfaced two PRs later and needed its own PR (#28) and review (`4ea217ec`) | UI agents run the full integration suite once before reporting | `ui-developer.md` | Layout and nav regressions are caught in the PR that causes them |
| 5 | Three parallel UI agents each did browser checks in the shared Chrome tab group. They hit 9 tab and navigation errors, which drove their call counts to 93–129 (`4ea217ec`) | Browser checks only when the brief asks; the orchestrator does one after the merges | `ui-developer.md` | Fewer calls per UI agent, and no tab-group collisions |

**Review (PR #30):** one specialist review (fullstack), approve with fixes. Two lows, fixed with no further round:
- The fresh-fixer rule now also covers specialist reviews and re-checks.
- The worktree note had given the wrong cause: the build already runs `npm ci`. The failures came from `SkipTailwind`.
