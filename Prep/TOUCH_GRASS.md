# Touch Grass: "Are you still coding?"

> **SCRAPPED (7 Dec 2026).** Hooks can't run `/clear`, so the idea shrinks to roughly a skill plus a few hooks. Not enough to show off as the interview build. Kept for reference.

A Claude Code plugin made of hooks. It works like Netflix's "Are you still watching?" prompt, but for coding sessions. When you've been at it too long, or the session's context is getting heavy, it pauses you. If you choose to wrap up, it **saves your decisions and progress to a markdown handoff**, tells you to start a clean session, and (with the Stay In or Go Out app) tells you whether it's worth going outside. The next session starts by reading that handoff, so nothing is lost.

**The useful part** is the handoff and the clean-session loop. **The fun part** is the Netflix prompt and the weather nudge.

Hook facts come from the official docs (code.claude.com/docs/en/hooks.md), checked on 7 Dec 2026. Anything marked *(check)* wasn't confirmed.

---

## What the user sees

```
you> add the pass filter tests

  🍿 Are you still coding?
  3h 10m this session · context is getting heavy (≈70%)
  Outside: dry, 9°C until sunset at 15:58. ISS pass at 17:42.

  still here   snooze 45 min and carry on
  wrap up      save a handoff, then take a break
```

- **`still here`**: a snooze. Each snooze is shorter (45, then 30, then 15 minutes) and the message gets cheekier ("Third episode in a row…").
- **`wrap up`**: Claude writes the handoff, a check confirms the file exists, and you get: *"Saved to `.claude/handoffs/2026-12-07-1840.md`. Run `/clear` (or close the terminal) and go outside. Your next session will pick up from the handoff."*
- **The next session** starts with the handoff loaded: *"Resuming from the 18:40 handoff: 3 decisions, 2 open questions, next step: wire the cloud filter."*

---

## How it works with hooks

| Hook event | What it does | Mechanism (from the docs) |
|------------|--------------|---------------------------|
| **SessionStart** (`startup`, `clear`, `resume`) | Records the session start time in a state file keyed by `session_id`. If a recent handoff exists, adds it to Claude's context | Adds context through stdout or `additionalContext`. There's no built-in duration field, so the start-time file is needed |
| **UserPromptSubmit** | Works out the elapsed time and how heavy the context is. Over the threshold and not snoozed, it **blocks the prompt** with the "Are you still coding?" message. It also catches the two replies: `still here` (set a snooze and block, so the reply doesn't go to Claude) and `wrap up` (let it through with instructions for Claude to write the handoff) | `{"decision":"block","reason":…}` shows the reason to the user. Default timeout 30s, so **set it to about 3s** and cache the weather |
| **Stop** | After a wrap-up, **checks** that the handoff file was written and contains the required sections. If not, it blocks the stop and tells Claude to finish the handoff | `{"decision":"block","reason":…}`. Check `stop_hook_active` so it can't loop (Claude Code also caps this at 8 continuations) |
| **PreCompact** | **Safety net:** before compaction, saves a *plain* snapshot (git status and diff stats, files edited, the last few prompts) with no AI involved, so nothing is lost even if you never wrap up | A command hook; it can't block, which is fine |
| **Notification** (`idle_prompt`) | Optional: if you're over the threshold and walk away, a desktop notification says "Are you still coding?" | A PowerShell or OS notification run from the hook. Claude Code has no built-in way for a hook to raise an OS notification |

### Two layers of handoff
1. **Plain snapshot**: the hook script writes it on PreCompact and on wrap-up. It's always correct, never wrong, and costs no tokens, but it has no narrative.
2. **Claude's handoff**: written on wrap-up, it covers the *why*: decisions, open questions and next steps. **A check then confirms it exists**, so you trust it because it was checked.

### Handoff template (Claude fills it in, and the Stop hook checks the headings)
```markdown
# Handoff 2026-12-07 18:40 (session abc123, 3h 10m)
## Goal of this session
## Done
## Decisions (decision, why, alternatives rejected)
## Open questions / risks
## Next steps (first one is concrete enough to start cold)
## Files touched
```
These also feed **your interview evidence log** for free. Every break gives you a dated record of decisions and progress.

---

## Where the AI adds value
- **Deciding when to interrupt:** plain rules on time, context size, snooze count and time of day. No AI.
- **The handoff itself:** AI, because only Claude knows *why* it made each decision. The checks keep it honest.
- **The nudge text:** fixed templates by default (they're testable and predictable). Optionally a local model makes them cheekier, with the templates as the fallback.

---

## Does this reinvent anything?
| Existing | How Touch Grass differs |
|----------|-------------------------|
| `/clear`, `/compact`, auto-compaction | They don't tell you *when*, and compaction quietly loses detail. Touch Grass prompts you at the right moment and saves a handoff first |
| Claude Code's auto-memory | It stores lasting facts, not "where I was and what I decided this session" |
| Community "handoff" slash commands | You have to remember to run them. The new bits are the **trigger**, the **check that the handoff exists**, the **plain safety net** and the **reload on the next session start** |
| Break-reminder apps | They don't know your coding session or the weather, and can't save your work context |

---

## Making the clear automatic
Checked against the docs (commands, hooks, keybindings, CLI reference) on 7 Dec 2026: **no hook, skill or plugin can run `/clear` or `/compact` itself.** There are three ways round it:

| Mode | How | Automatic? | Supported? |
|------|-----|------------|------------|
| **1. Auto-compact takeover** | When context gets heavy, Claude Code compacts it on its own. A PreCompact hook's stdout **becomes the compaction instructions** (up to 10k characters), so Touch Grass makes the summary *a handoff in our template*. It also writes the handoff file. Then the SessionStart `compact` hook adds the handoff back. Use `/autocompact <tokens>` so compaction starts earlier (or use the setting, *check* its key name) | **Fully automatic**, nothing to type | ✅ Documented |
| **2. One-key break** | Bind a key to clear in `keybindings.json`, e.g. `"ctrl+x g": "command:clear"`. The nudge ends with *"Press Ctrl+X G to clear and go."* The SessionStart `clear` hook then loads the handoff | One keystroke | ✅ `command:<name>` is documented with `compact` as the example. **Check** that `clear` works too |
| **3. Full-auto wrapper** (experimental) | Launch with `touchgrass` instead of `claude`. It runs `claude` in a loop. On `wrap up`, once the handoff is checked, the session ends and the wrapper **relaunches** with `claude --append-system-prompt-file <handoff.md> "Resume from the handoff"`. That's a new process, so a truly clean context | **Fully automatic**, including the restart | ⚠️ Relaunching is fine, but **ending the session from a hook isn't documented** (`continue: false` stops Claude, but whether it exits the process is unconfirmed). Ending the parent process is a workaround that needs a spike |

**Default:** Mode 1 handles the silent "context is full" case, and Mode 2 handles the "time for a break" case. Mode 3 is a stretch goal, behind a flag, after a 30-minute spike.

The flow below describes Mode 2.

## How the next session starts
**One keystroke, and no "continue from X".**

1. You reply `wrap up`. Claude writes the handoff, the check confirms it, and you're told to take a break.
2. **You press the clear key** (or type `/clear`, or close the terminal).
3. **SessionStart fires automatically** (`source` = `clear`, or `startup` next time you launch `claude`). The hook finds the latest *unused* handoff for this repo and adds it to Claude's context, then marks it as used.
4. Your first prompt can be anything ("carry on", or the next task). Claude already has the handoff. The added context tells Claude to **start its first reply by naming the handoff it loaded**, so you can see it worked: *"Picked up the 18:40 handoff: next step is wiring the cloud filter."*

Rules:
- **`resume`** (via `--resume`) does **not** load a handoff, because the old context is still there.
- Handoffs older than a set age (default 24 h) aren't loaded automatically. Claude just mentions they exist.
- Handoffs are per repo (keyed on `cwd`), so a handoff from one project never appears in another.
- `/touch-grass:resume <file>` loads a specific older handoff by hand if you need one.

## Is it an "application"? (the brief says "a working application, not just a repository")
A hooks plugin alone is closer to a tool than an app. To make it clearly an app, add **a small local "break log" page**: sessions, breaks taken versus snoozed, a handoff timeline, today's sunrise and sunset, and when your sessions run longest. The weather comes straight from Open-Meteo. (There's no separate Stay In or Go Out app.)

## The weather and daylight element
From Open-Meteo, with no key: current conditions, the hourly forecast, and **daily sunrise and sunset**. Location comes from config (latitude and longitude). It's cached for 30 minutes, with a 3-second timeout that falls back to a time-only message. The nudges change with the light:
- **Daylight left:** *"Sunset in 40 min (15:58), dry and 9°C. Last chance for daylight."*
- **Golden hour:** *"Golden hour starts 15:20. Worth a walk."*
- **Dark already:** *"The sun set 2h ago. You missed it. At least stretch."*
- **Morning start:** *"Sunrise was at 08:05 and you've been coding since 07:30. Breakfast outside?"*
- **Raining:** *"It's raining, so you're excused. Make a cup of tea instead."*

---

## Build notes
- **Language:** Python hook scripts (cross-platform, quick to start). Each hook reads JSON on stdin and writes JSON on stdout, so it's a **pure function you can test** with saved example inputs and a fake clock.
- **Distributed as a plugin:** a `hooks/hooks.json` file using `${CLAUDE_PLUGIN_ROOT}` and `${CLAUDE_PLUGIN_DATA}` for state. Install is one command, and a team can adopt it (SDG is standardising on Claude Code).
- **State:** a small JSON or SQLite file under the plugin data folder: session start, snoozes, last nudge, cached verdict.
- **Config:** first nudge after N hours, snooze steps, the context-size limit, quiet hours, location, strictness (gentle, Netflix, or "won't let you continue").
- **Context size:** read the size of the file at `transcript_path` as a rough estimate, or the token usage recorded in it *(check)*. The transcript format isn't a public contract, so pin the version and test against saved transcripts.
- **Demo:** environment-variable overrides (`TOUCH_GRASS_NOW`, `TOUCH_GRASS_THRESHOLD=1m`) so you can trigger it live in seconds.

### Risks *(check before building)*
- Whether `systemMessage` shows to the user on UserPromptSubmit and Stop isn't confirmed, so rely on `decision: block` + `reason`, which is.
- Whether `session_id` stays the same across `--resume` isn't confirmed. Fall back to `transcript_path`.
- A UserPromptSubmit hook runs on **every prompt**, so it must be fast. Cache the weather for 30 minutes and use a 3-second network timeout that falls back to a time-only message.
- Windows: test the PowerShell notification and the Python launcher path inside a plugin.

---

## Effort
| Piece | Evenings |
|-------|----------|
| SessionStart, UserPromptSubmit and the snooze state machine, with tests | 0.75 |
| Wrap-up flow: handoff instructions, Stop-hook check, reload on SessionStart | 0.75 |
| PreCompact plain snapshot | 0.25 |
| Weather, sunrise and sunset nudges (Open-Meteo) | 0.25 |
| Plugin packaging and the demo overrides | 0.25 |
| Break-log page | 0.5 |
| Fixed overhead (CI, review, security, README) | 1 |
| **Total** | **about 3.75 (L)** |

For a Thursday interview, drop the Notification popup and the break-log charts. That leaves the core loop: nudge, snooze, wrap up, handoff, check, clean session, reload.

**Dogfooding:** install it in this repo on day one. Every handoff it writes while you build it becomes a dated entry in your interview evidence log.
