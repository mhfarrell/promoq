# Ideation log: choosing what to build (7 Dec 2026)

**Purpose:** evidence for criterion **02, working with the agent**. It shows Claude Code being used as a **sparring partner to test ideas before building**, not as a code generator that gets pointed at the first idea.

**Scope:** this was **pre-build exploration, outside the brief's build work**. It's included to show the method, and its token usage is reported separately from the build (see below).

**Session:** one Claude Code session (Opus, medium effort, as orchestrator). ⚠️ It ran through Matt's **OmniRoute gateway**, not `claude-direct`. `/cost` shows the gateway aliases `tier-standard` and `tier-fast`. So it can't be confirmed that every request was served by Claude, although the gateway's first choice for both tiers is Claude. **Build sessions must start with `claude-direct`** (the Claude-only decision in `BRIEF_BREAKDOWN.md` Q10). **Nothing was built.** Every output was a document. Matt stopped any build or spike work explicitly: "don't build anything, this is just ideas".

Supporting documents: `BRIEF_BREAKDOWN.md` (the brief and job spec, analysed beforehand; kept private, not in the repo), `IDEAS.md` (every pass), `TOUCH_GRASS.md` (designed, then scrapped), `PROMOQ.md` (the current pick).

---

## The funnel
| Pass | Ideas in | Filter applied | Ideas out |
|------|----------|----------------|-----------|
| 1. Broad list | 11 (CI agents, dashboard spin-offs, boring to out-there) | The brief's rubric, job spec fit, zero running cost, effort in evenings | Ranked list |
| 1b. Personal interests | +8 (space and cooking, drawn from Matt's own repos) | "Choose something that reflects you" (brief p5) | 19 total |
| 2. **No reinventing** (Matt's rule) | 19 | "Can't redo something that already exists, or that Claude does out of the box" | 14 cut, 1 pick (ISS app), 1 backup |
| 3. Real-world test | Fridge-photo pantry | **Tested on a real fridge photo** | Cut: about 5 of 18 items identified with confidence |
| 4. Deeper dive | Stay In or Go Out, then Touch Grass (a Claude Code hooks plugin) | **Checked the official hooks docs** for what hooks can actually do | Cut: hooks can't run `/clear`, so it shrank to roughly a skill |
| 5. Matt's real needs | Music discovery, idea-critic agents, mock exams | Reinvention, cost, "is the AI the whole project?", rubric fit | **ProMoq picked**; music kept as an alternative; idea critic cut (it would be just a prompt) |
| 6. Spec | ProMoq | **Licence and source checks**, exam catalogue design, difficulty model | `PROMOQ.md` |

---

## Moments that show the method

### Claude pushed back on Matt's ideas
- **"Build on the AI dashboard / ISS tracker":** the brief's "build something new" point means an extension of an old repo can't show the method. Claude proposed a **new repo whose first commit is the lifted code, clearly labelled**, so the boundary is visible.
- **AI agents in CI:** Claude raised prior art (`claude-code-action`, headless `claude -p`) before it got near a build. That led to Matt's "no reinventing" rule.
- **Idea-critic agents:** cut using **Matt's own test** from Touch Grass ("too much like a simple skill").
- **The brief's "working application, not just a repository":** raised against the hooks-only plugin.

### Ideas were tested with evidence, not opinion
- **Fridge vision:** instead of arguing about whether vision models are good enough, Matt took a photo and Claude reported what it could and couldn't see. The verdict ("not accurate enough to present") came from data and took about 15 minutes.
- **Claude Code hooks:** a **Haiku subagent** (`claude-code-guide`) read the official hooks docs twice: once for capabilities, and once for "can anything run `/clear`?". It flagged anything unconfirmed as UNCONFIRMED. The finding that **nothing can trigger `/clear`** killed Touch Grass before any code was written.
- **Licensing:** web checks found that Gray's 1918 edition is public domain in the US, with UK status unverified. They also showed that **OpenStax A&P, the obvious free alternative, forbids being fed into an LLM** ("may not be… ingested into large language models or generative AI offerings"). Claude was about to recommend it, and **checking the book's own page before recommending it caught the problem.**
- **Prior art in medical question banks:** a search turned up existing UKMLA banks. Matt made an informed call ("I don't mind if it exists"), which reframed ProMoq as *an engine for your own material*.

### Where Matt took over or corrected Claude
- **Set the filter:** "no reinventing the wheel", which removed 14 of 19 ideas.
- **Cut ideas** Claude had designed in detail: Touch Grass ("too much like a simple skill") and the fridge vision ("not accurate enough to present").
- **Corrected a factual call:** Claude dropped "Doctorate" as a difficulty level ("assessed by thesis and viva"). Matt pointed out that doctorates involve exams. He was right (US MD, PharmD and DPT exams, and the taught modules of professional doctorates), and it was restored.
- **Set the scope boundary:** "don't build anything". Claude had offered a 20-minute generation test, and it stayed an offer.
- **Product shape:** uploads of your own PDFs, an exam catalogue that can be looked up by name, and difficulty levels. These were Matt's product decisions. Claude added the "thinking skill" setting (Bloom's levels) because the mix of thinking skills is what actually makes multiple-choice questions harder.

### Model choices during ideation
| Task | Model / tool | Why |
|------|--------------|-----|
| Orchestration, analysis, writing the docs | Opus (main session) | Judgement-heavy |
| Two documentation lookups (hooks, `/clear`) | **Haiku** subagent (`claude-code-guide`), about 45k and 86k tokens | Lookups are cheap, and it kept the doc text out of the main context |
| Two pre-decision reviews | Advisor (Fable, a stronger reviewer model) | Before committing to an approach; it flagged prior art, licensing and "run a test before writing a spec" |
| Web search and fetch (5 calls) | Built-in tools | Licences, exam sources, prior art |

### Session token usage (`/cost`, end of session): **reported separately from the build**
| Model (as reported) | What it did | Input | Output | Cache read | Cache write |
|---------------------|-------------|-------|--------|------------|-------------|
| `tier-standard` (Opus via OmniRoute) | Main session: analysis, searches, all the docs | 212 | 77.1k | 9.2M | 152k |
| `tier-fast` (Haiku via OmniRoute) | 2 documentation-lookup subagents, 3 web searches | 1.6k | 37.5k | 526k | 371k |
| `claude-fable-5-2` | 2 advisor reviews | 224.5k | 5.4k | **0** | **0** |

1h 31m elapsed, about 20 minutes of API time. The "755 lines added" are all markdown docs, not code.

**What the numbers teach (to apply during the build):**
- **Context discipline worked in the main session.** 98% of input tokens came from the prompt cache across 61 requests, with 1 miss.
- **The "cheap" lookups weren't small.** The two Haiku subagents wrote **371k tokens to cache, more than twice the main session (152k)**, because they read whole documentation pages. Next time: ask narrower questions, or open the one relevant doc section directly.
- **Advisor calls don't use the cache.** Each one resends the whole transcript (about 112k tokens per call), so they get heavier as a session gets longer. Use them early in a session and at real decision points, not routinely.
- **Use `claude-direct` for the build.** That gives Claude-only figures with real model names instead of gateway aliases.

---

## Kill criteria that emerged (reusable for future decisions)
1. **Reinvention:** an existing product, or Claude Code out of the box, already does the core job.
2. **Demo accuracy:** if the AI can visibly get it wrong live, it can't be the centrepiece unless there's a checking step.
3. **Platform limits:** check the docs *before* designing around a capability (the hooks and `/clear` finding).
4. **Licence for AI use:** "free to read" is not "free to feed into an LLM".
5. **Is the AI the whole project?** If the product is just a prompt, it's a skill, not an app.
6. **The brief:** it must be a running application, cost nothing to run, and fit the time available.

## What it took and what it saved
- **Spent:** one evening of ideation, and zero lines of code.
- **Avoided:** at least three builds that would have failed on demo day or been hard to defend:
  - fridge vision (accuracy)
  - Touch Grass (it can't do the one thing that made it worthwhile)
  - an OpenStax-based demo (its licence forbids LLM use)

## What I'd change next time
- Apply the **no-reinventing filter in pass 1**, not pass 2. It would have saved a round.
- **Ask about personal interests first.** The strongest ideas (ISS, music, mock exams) came from Matt's real life, not from the generic list.
- **Check the platform docs at the first mention of a mechanism.** Touch Grass got a full design before the `/clear` limit was found.
