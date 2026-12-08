# SDG build: project ideas

Ideas for the Sanderson second-stage build, checked against `BRIEF_BREAKDOWN.md`: the 5 criteria (section 4), the job spec fit (section 6b), and the zero-cost rule (Q13, Q17).

---

# Second pass: cutting the wheel reinventions (7 Dec 2026)

**The filter:** cut any idea where an existing product, or Claude Code out of the box, already does the core job. An idea survives only if it has a **gap the existing tools leave**, or if it's **your own product** you're growing.

## Verdicts

| # | Idea | Verdict | Who already does it |
|---|------|---------|---------------------|
| 1 | Agent Gate (agents in CI) | ❌ Cut | `anthropics/claude-code-action`, headless `claude -p`, `/code-review`, subagents and workflows. Claude Code *is* the orchestrator |
| 2 | Model Watch bot | ❌ Cut | OpenRouter's own model pages, plus AIDashBoard already does this |
| 3 | Claude Code cost ledger | ❌ Cut | `ccusage`, `/cost`, and Claude Code's OpenTelemetry export. **Use `ccusage` for your cost evidence instead** |
| 4 | Guardrail hooks | ❌ Cut | Permission deny rules, the sandbox, and OpenTelemetry. Hooks are the mechanism, not a product |
| 5 | Bank categoriser | ❌ Cut | Banking apps (Monzo, Emma and similar) |
| 6 | Bill splitter | ❌ Cut | Splitwise |
| 7 | Commute digest | ❌ Cut | Citymapper and National Rail alerts |
| 8 | Game night picker | ❌ Cut | BGG collection filters and board game apps |
| 9 | Card price watcher | ❌ Cut | Price-alert sites such as MTGStocks |
| 10 | Pattern repeat detective | 🟡 Wildcard | Not much does exactly this, but it's fiddly computer vision and unrelated to your interests |
| 11 | Duelling reviewers | ❌ Cut | `/code-review` and second-model review setups |
| 12 | **ISS pass alerter** | ✅ **Pick** | Spot the Station, Heavens-Above and ISS Detector alert on passes. **Gap:** your own installable web app (no app store), alerts filtered by cloud cover, ISS *and* Tiangong, and it grows your existing ISS_Tracker product |
| 13 | ISS guessing game | ➕ Fold into #12 | A feature of the app, not its own build |
| 14 | Launch calendar feed | ➕ Fold into #12 | Launch sites already publish calendars. Launch reminders become a push notification type in #12 |
| 15 | ISS transit finder | ❌ Cut | transit-finder.com |
| 16 | Recipe box | ❌ Cut | Paprika, Mealie, Tandoor |
| 17 | Sunday roast scheduler | 🟡 Backup | Timer apps exist, but few work back from a serve time across shared oven and hob space |
| 18 | Cookbook photo to recipe | ❌ Cut | Paprika and Mealie import |
| 19 | Fridge raid | ❌ Cut | Supercook |

## Where the AI orchestration goes instead

Your instinct is right: an agent-orchestration *product* would only rebuild Claude Code. So put the orchestration in **how you build**, which is exactly what criterion 02 is scored on:
- a plan and spec, then **subagents per work package**, each with a model and effort pick (Opus for pass maths and push security, Sonnet for the web-app boilerplate, Haiku for lookups)
- **hooks** that run the tests after edits, and `/security-review`
- a **second-model review** of each change
- **`ccusage` and `/cost` snapshots** for every session, kept in the evidence log

This is more convincing than an orchestration app, because the panel watches you *use* Claude Code well, and that's the thing SDG is standardising on.

---

## The pick: ISS Tracker, a web app with push notifications ("look up now")

**One line:** a new, installable version of your ISS tracker. It sends a phone notification **only when a pass is worth going outside for**: the station is sunlit, your sky is dark, the pass is high enough, and the cloud forecast is clear. It doubles as a portfolio piece.

### Can you build on the old app and still pass the "new build" test (Q9)?
Yes, if you're open about it. Start a **new repo**. The first commit is code you **lift from ISS_Tracker** (`TleService`, the pass model, the map JavaScript), labelled as such. Everything after that commit is the visible Claude Code build: SQL, push, the installable web app, tests and CI. On the day you can say: "this is my existing hobby app, and here's the line where this exercise starts." Later it can replace the old repo as your portfolio version.

### Minimum version (3 evenings including overhead)
1. **Pass engine.** Orbit data from CelesTrak, then visible passes for a location: rise and set times, direction, highest point, and whether the station is sunlit while you're in darkness. This is **pure functions with a clock you can fake in tests**, and heavily unit-tested.
2. **Weather filter.** The Open-Meteo cloud-cover forecast (keyless) at the time of the pass, then a "go / maybe / skip" verdict.
3. **Installable web app.** A web manifest and a service worker, so it installs to the home screen and works offline with the last pass list it fetched. The pass list page reuses the map from ISS_Tracker.
4. **Web push.** Standard browser push (VAPID), so there's **no Firebase and no app store**. You subscribe and pick a lead time and a cloud threshold. Subscriptions are stored in SQL. A scheduler sends "ISS in 10 min, rises WSW, highest point 62°, 15% cloud".
5. **A "send test pass" button.** You can't wait for a real pass during the interview. The faked clock that makes the tests possible also makes the demo possible.

**Stretch, in order:** Tiangong as well (your app already tracks it), launch reminders (#14 folded in), the guessing game (#13), and a "point your phone" compass arrow using the phone's orientation sensor, which would make a great demo moment.

**iOS caveat:** web push on iPhone works only once the app is **added to the home screen** (iOS 16.4 or later). Plan the demo on Android or desktop Chrome, or install it beforehand.

### Hosting: the real design decision (good criterion 01 material)
Push alerts need something that **wakes up every few minutes, reliably**. That rules out some free tiers:

| Option | Stack | Cost | Catch |
|--------|-------|------|-------|
| **A. Cloudflare** (Pages + Workers + D1 + cron triggers) | TypeScript, with `satellite.js` for the orbit maths | Free, no card | Not C#. Sending web push from a Worker means doing VAPID signing yourself with WebCrypto or a small library. You've used `wrangler` (HotelFinder) |
| **B. .NET API + Blazor WebAssembly installable app** on a free container host | C#, the spec's stack. Blazor WebAssembly has an installable-app (`--pwa`) template, and there's a `WebPush` NuGet package | Free tiers usually **sleep when idle**. A sleeping app can't send a push on time | You need an always-on scheduler. **GitHub Actions cron is not one**: it can run 10–15+ minutes late, which defeats "pass in 10 min" |
| **C. .NET on an always-on small VPS** | C# | Hetzner is about €4 a month, Oracle's always-free tier needs a card | Not strictly "costs nothing" for the brief. It's fine as your portfolio host after the interview |
| **D. Hybrid** | .NET API on a free host (sleeps) + a Cloudflare Worker cron that wakes it and sends the pushes | Free | Two platforms to explain, but a nice "I designed around free-tier limits" story |

**Lean:** **B with a reliable trigger (D)** if you want the C# job-spec match. **A** if you want the simplest truly free, always-on setup and are happy to say "I picked TypeScript because the platform fit beat the language fit". Either way, the free-tier trade-off is a strong talking point. Check current free-tier terms before choosing, because they change often.

### Why this pick wins on the rubric
- **01 Engineering:** pure pass engine, scheduler, push delivery and storage are clearly separated. You have a real scaling story ("a pass is per location, so at 10x users, bucket users into grid cells and compute once per cell").
- **02 Agent:** the orchestration story above.
- **03 Quality:** the pass maths can be checked against Heavens-Above as an oracle (a great "how I verified the agent's maths" example), plus faked-clock tests, `/security-review` on the push endpoints and stored subscriptions, and a second-model review.
- **04 Live:** an installable app on a public URL, installed on your phone, with a documented rebuild from scratch.
- **05 Change:** free-tier scheduler limits and iOS push quirks will hand you real friction to talk about.

### Ruled out: fridge-photo pantry (tested 7 Dec 2026)
One wide photo of Matt's fridge, read by Claude vision: about 5 items identified with confidence, about 5 plausible guesses, and about 8 unknown (opaque bags, labels facing away, items blocked by other items). That's **not accurate enough to demo**, and a local model would do worse. A Tesco receipt or order email would be far more accurate as an input, which is noted in case cooking comes back.

### Backup: #17 Sunday roast scheduler
If the ISS orbit maths fights back by the end of evening 1, switch to this. It's a scheduling algorithm with oven and hob constraints, a timeline view, and the same web push and installable-app work, so nothing you built for push is wasted.

---

# Third pass: "Stay In or Go Out?" (7 Dec 2026)

**One line:** at 5pm each day you get a push notification: *"Go out: dry, 14°C until 22:00, and there's a £8 jazz night 12 min away."* Or: *"Stay in: rain from 18:00. Tonight's hidden gem on Netflix is X, and here's a dish to cook with it."* Tap it for the reasoning and the alternatives.

## Data sources (all free; check current terms)
| Need | Source | Notes |
|------|--------|-------|
| Weather, sunset, air quality and pollen | **Open-Meteo** | No key needed |
| Local events (UK) | **Ticketmaster Discovery API** and **Skiddle API** | Free keys. Eventbrite removed its public search API, so don't count on it |
| "What's on Netflix" | **TMDB** `discover` with `with_watch_providers` (Netflix) and `watch_region=GB` | **Netflix has had no public API since 2014.** TMDB's provider data comes from JustWatch and must credit it |
| Recipes, for the stay-in pairing | **TheMealDB** | Free test key |
| ISS pass tonight (optional bonus) | CelesTrak + your `TleService` | A clear-sky pass adds a point for "go out" |

## "Hidden gem", defined so it's testable
On Netflix in the UK, **highly rated but little known**: TMDB rating ≥ 7.2, between 200 and 3,000 votes, and low popularity. Then filter by your taste. The thresholds are config, and the filter is a pure function with unit tests.

## Where AI genuinely adds value (and where it doesn't)
| Step | AI? | Why |
|------|-----|-----|
| The stay-or-go score (weather, distance, price, time) | **No.** A deterministic scoring function | It has to be testable and explainable, and work with AI switched off |
| Making sense of **messy event listings** (indoor or outdoor? vibe? suits a solo trip, a date or the family? affected by rain?) | **Yes.** Structured extraction against a schema | Event descriptions are free text, so rules fail on them |
| Your preferences in plain English ("gigs but no big crowds, under £15, no football") | **Yes.** Turned into filters once, then cached | Turns fuzzy taste into concrete filters |
| Picking **the** gem from the shortlist, with "because you liked Y" | **Yes.** It reranks about 20 candidates from TMDB | Taste matching is fuzzy, and the AI only sees a small, pre-filtered set, which keeps the cost tiny |
| **Dinner and a film:** pairing a dish with the film (a Korean thriller suggests bibimbap from TheMealDB) | **Yes.** The quirky, fun part | Cooking comes back with no machine vision |
| The one-paragraph explanation in the notification | **Yes.** It writes up the deterministic score | The score decides and the AI explains it, so a wrong answer is never down to the AI |

**Design rule (a strong criterion 01 point):** *the AI never decides; it interprets the inputs and explains the result.* With the AI off, you still get a verdict, a ranked list and a plain explanation. The AI runs on a local model through Ollama or the Gemini free tier, or on your own Claude key if you choose to switch it on (off by default).

## The quirky AI hook Claude Code doesn't do: "Touch Grass"
A **Claude Code hook** that becomes a second client of the app. When a coding session has run more than about 2 hours and the verdict API says "go out" (dry, sunny, maybe an ISS pass at 21:04), the hook:
1. shows you a nudge: "3h 10m in. It's 16°C and dry until sunset at 16:02. Go outside."
2. adds a line to Claude's context telling it to **suggest a clean stopping point and summarise the work so far** before you go.

Claude Code has nothing like this built in. It's quirky, it uses hooks (the feature SDG cares about), it reuses the app's API (a nice "two clients, one service" boundary for criterion 01), and it makes a memorable live demo. It's about half an evening once the API exists. Check the hooks documentation for which events can show messages and add context before building it.

**Alternative hook, useful as interview evidence:** a "takeover tracker" that logs every time you deny a tool call or interrupt Claude, building the "where I took over" timeline that criterion 02 asks for. Less fun, but more useful.

## Scope and effort
| Layer | Effort | Notes |
|-------|--------|-------|
| **Minimum:** weather + Ticketmaster/Skiddle + TMDB gem, the deterministic score, an installable web app showing the verdict | 1.5 evenings | Works with AI off |
| AI: event extraction, gem reranking, the explanation | 0.5 evening | Behind a provider interface, with a faked provider in tests |
| 5pm push notification | 0.5 evening | A **daily** alert doesn't mind a cron that's 15 minutes late, so the GitHub Actions or free-host scheduler problem from the ISS idea goes away |
| Fixed overhead (CI, review, security, deployment) | 1 evening | |
| **Total** | **about 3.5 evenings (L)** | Too much for Thursday. Fine for Tuesday 15th. On Thursday, drop to minimum + AI + the Touch Grass hook, and leave push and the dinner pairing as stretch goals |
| Stretch | — | Dinner-and-a-film pairing, ISS pass bonus, takeover tracker |

## Reinvention check
Each part exists somewhere: weather apps, event apps (Dice, Skiddle), and streaming finders (JustWatch, Reelgood). **The decision layer, the dinner pairing and the Touch Grass hook don't**, and nobody combines them. That's the honest framing to give the panel.

---

# Fourth pass: things Matt is actually doing (7 Dec 2026)

Touch Grass was **scrapped** (hooks can't run `/clear`, so it shrank to roughly a skill). These three come from real needs.

## A. Edge Finder: new music, not "more of the same"
**Pitch:** discovery tuned for **novelty, not similarity**. It maps your library into taste clusters, **ignores the context playlists** (your daily chill-out one), then goes *out to the edges*: artists two or three steps away in the similarity graph, with few listeners, that you've never played. An **adventure dial** controls how far it goes. Each week it builds a playlist in Spotify.

- **Data:**
  - **Spotify Web API:** read your library and playlists, and create the output playlist. Note that Spotify **removed Recommendations, Related Artists and Audio Features for new apps in Nov 2024**. A personal app in development mode should still be fine (check the current limits).
  - **Last.fm API** (free key): `artist.getSimilar`, tags, listener counts.
  - **ListenBrainz and MusicBrainz** (open): similarity data and tags.
- **Where AI adds value:**
  - describing each taste cluster in words ("brass-heavy dark jazz", "Japanese city pop")
  - proposing adjacent-but-different directions
  - a one-line "why this might land" per track
  - learning from 👍/👎 to adjust the dial

  The graph walking and filtering are ordinary code, so they're testable.
- **Reinvention check:** Discover Weekly, Last.fm and ListenBrainz already recommend music. ⚠️ **Spotify already has "Exclude from your Taste Profile" on playlists**, which may fix the chill-out problem for free. The gap that remains is **novelty as the goal**, plus the dial.
- **Demo risk:** music taste is subjective, so the panel can't judge whether the picks are "good". Demo the *mechanism* instead: the taste map, the dial and a generated playlist.
- **Effort:** M–L (about 2 core evenings). Spotify's API restrictions are the biggest unknown, so **do a 30-minute API spike first**.
- **Verdict: 🟦 the most fun.** Strong personal story, medium rubric fit.

## B. Devil's Advocate: agents that critique your idea
**Pitch:** submit an idea. Agents then argue *against* it: a critic, a competitor scan, a local-area check where relevant, a cost and risk estimate, and finally a scorecard with kill criteria.

- **Reinvention check:** ❌ **Fails your own Touch Grass test.** Without search grounding it's a prompt chain that Claude or ChatGPT does with one good prompt, and it's essentially what we've been doing in this conversation. "Idea validator" products already exist.
- **Runtime cost:** several agents plus web search on every request is hard to keep free.
- **The AI is the whole project** (the section 6b pitfall).
- **Verdict: ❌ Cut as the build.** **Use it in your method instead**: run a critic subagent against your chosen idea on day 1, and show the output in the presentation (criterion 02).

## C. Mock Exam Coach: RAG over textbooks and past papers
**Pitch:** for your mate's professional exam:
- **ingest** the textbook and past papers
- **learn the exam's blueprint** from the past papers (topic weighting, number of questions, difficulty mix)
- **generate** multiple-choice mock exams to that blueprint, with each question **citing the textbook passage** it came from
- **grade** your answers and show **strong and weak areas** by topic over time
- **aim the next mock at your weak areas**

- **Where AI adds value, and the engineering around it:**

  | Step | AI? | Notes |
  |------|-----|-------|
  | Chunk and embed the textbook | Embeddings | A local model (`nomic-embed-text` in Ollama), stored with `sqlite-vec` or Postgres `pgvector` |
  | Pull the blueprint from past papers | LLM extraction | Checked against a schema |
  | Generate questions from retrieved passages | LLM | Must cite its source passage |
  | **Check each question** | **A second model** checks the answer key against the cited passage; a second pass checks the distractors are plausible but wrong | Questions that fail go to a review queue. **This is criterion 03 evidence built into the product** |
  | Take the test, grade it, track topics | **No AI** | Pure code and SQL, fully testable |

- **Zero-cost runtime (a strong criterion 01 point):** generation happens **in batches, once, at ingest time**. That builds a **checked question bank** in the database. Taking and marking a test needs **no model at all**, so serving costs nothing and can't hallucinate live.
- **Measurable quality:** report numbers such as *"N questions generated, X% passed the check, Y% were sent to review, and these were the failure types."* That's a real evaluation story.
- **Reinvention check:** ⚠️ NotebookLM, Quizlet and ChatGPT's study tools can already quiz you from documents. Your differentiators are **mirroring the real exam's blueprint**, **checked answer keys with citations**, and **tracking weak areas across mocks with adaptive targeting**.
- **Copyright:** don't put the textbook or past papers in a public repo. Demo with an **open textbook** (e.g. OpenStax, CC BY) and public sample questions. Your mate uses the real material privately.
- **Real user:** your mate. That fits "working directly with users" in the job spec, and gives you a user-feedback story.
- **Effort:** about 2.5 core evenings (ingest and RAG 0.75, blueprint 0.25, generation and checking 0.75, test UI and analytics 0.75) plus 1 evening of overhead, so **about 3.5 (L)**. For Thursday, cut adaptive targeting and limit it to one textbook and one paper.
- **Stack:** Python (FastAPI) + SQLite with `sqlite-vec`, or Postgres with `pgvector`. Python has the strongest RAG ecosystem, which is a reasonable trade against the spec's C#.
- **Verdict: ✅ The strongest so far.** It directly matches "building AI-enabled applications", RAG shows real engineering, the checking step gives the best quality story of any idea, and it has a real user.

## Fourth-pass ranking
1. **C. Mock Exam Coach**: the best rubric and job-spec fit, and showcases RAG and evaluation.
2. **A. Edge Finder**: the most fun. Pick it if passion matters more than fit, but spike the Spotify API first.
3. *(still standing)* the ISS "tonight's sky" app: the safe, predictable choice with no AI risk in the demo.
4. ~~B. Devil's Advocate~~: becomes a step in your build method instead.

---

# First pass (kept for reference; superseded by the second pass above)

## How to read the effort column

**Effort = core app only, in evenings (about 3 hours each).** Every idea also carries a **fixed overhead of about 1 evening**: GitHub repo and Actions CI, tests, a second-model review, `/security-review` plus a dependency audit, deployment, and the evidence log. So "1 evening" really means about 2.

| Size | Core app | With overhead | Fits a Thursday interview (about 3 evenings)? |
|------|----------|---------------|------------------------------------------------|
| **S** | ≤ 1 evening | about 2 | Yes, with room for polish |
| **M** | 1.5–2 evenings | about 3 | Yes, but tight |
| **L** | 3+ evenings | 4+ | Only if the interview is Tuesday 15th |

**Flavour:** 🟫 boring (solid, predictable), 🟦 middle, 🟪 out there.

**About your two seeds:** Q9 says to build something *new*, because an extension of an old repo doesn't show your method under their brief. So the dashboard ideas below are **new, small repos that lift patterns** from AIDashBoard (the snapshot, diff and alert engine, the OpenRouter catalogue reader, the cost maths), not features added to it. AIDashBoard also depends on your personal OAuth logins and a Pi, which is weak for criterion 04 (standing it up from scratch). The spin-offs stick to **keyless public sources** so anyone can clone and run them.

---

## Summary table

| # | Idea | Flavour | Effort | Stack | Integration | AI step (zero cost) | Best criteria |
|---|------|---------|--------|-------|-------------|---------------------|---------------|
| 1 | **Agent Gate**: agents in a CI/CD pipeline | 🟦 | **M** | Python + SQLite, a GitHub Action | GitHub PR events, PR comments, SARIF | Core feature. Ollama, BYOK off by default, or a replay mode | 02, 03, 01 |
| 2 | **Model Watch bot** (dashboard spin-off) | 🟦 | **S** | Python + SQLite | OpenRouter catalogue, then Teams/Telegram/Discord webhook | Optional one-line "why it matters" summary | 04, 01 |
| 3 | **Claude Code cost ledger** (dashboard spin-off) | 🟫 | **S** | Python + SQLite + a small web UI | Local Claude Code transcripts (`~/.claude/projects/*.jsonl`) | None needed | 02, 01 |
| 4 | **Guardrail hooks**: a Claude Code policy pack and flight recorder | 🟪 | **M** | Python (hook scripts) + SQLite + a timeline page | Claude Code hooks (PreToolUse/PostToolUse) | None. Deterministic rules on purpose | 02, 03, 01 |
| 5 | **Bank export categoriser** | 🟫 | **M** | Python or .NET + SQLite | CSV import (your bank's export) | Local LLM only for unknown payees, rules first | 01, 03 |
| 6 | **Bill splitter bot** | 🟫 | **S** | Python or .NET + SQLite | Telegram or Discord bot | None | 01, 04 |
| 7 | **Commute disruption digest** | 🟫 | **S** | Python + SQLite | TfL / National Rail API, then a morning Teams/Telegram message | Optional summary | 04 |
| 8 | **Game night picker** | 🟫 | **S** | Python or .NET + SQLite | BoardGameGeek XML API | None | 01, 04 |
| 9 | **Card price watcher** | 🟫 | **S** | Python + SQLite | Scryfall API (keyless), then a webhook alert | None | 04, 01 |
| 10 | **Pattern repeat detective** (Sanderson-flavoured) | 🟪 | **M–L** | Python + OpenCV + FastAPI | Image upload | **None on purpose**: classic computer vision, as a "where AI doesn't add value" story | 01, 05 |
| 11 | **Duelling reviewers**: a two-model diff debate | 🟪 | **M** | Python | GitHub PR diff | Claude vs a local model. **Risk: the AI becomes the whole project** | 03 |

---

## The ideas

### 1. Agent Gate: run specific agents in a CI/CD pipeline 🟦 M
**Pitch:** a `.agentgate.yml` in the repo maps **events** to **agents**. For example: "PR touches `migrations/**`, run the SQL-migration reviewer", or "PR opened, run the diff reviewer and the changelog writer". Each agent is a prompt file plus a model, a token budget and a JSON output schema. Results go out as a PR comment and SARIF, and the job **fails the build** above a severity threshold. Every run is logged to SQLite with its tokens and cost.
- **Pain it fixes:** reviews are inconsistent, and nobody knows what AI review costs per PR.
- **Zero-cost runtime (Q17):** (a) Ollama on a self-hosted runner, (b) BYOK through a repo secret, off by default, (c) a **replay mode** that plays back recorded responses so CI stays green and free with no key. SDG's key is switched off after the interview, so (c) is what keeps it demoable afterwards.
- **Prior art (the panel will ask):** Anthropic ships `anthropics/claude-code-action` and headless `claude -p`. Your differentiator is **provider-agnostic agents, per-agent budget caps, schema-validated verdicts that gate the build, and a cost ledger**. The alternative is to say honestly, "I wrapped `claude -p` with config, budgets and gating."
- **Demo:** pipelines are slow, so add a `agentgate run --event pr --diff fixtures/x.diff` CLI path for a live run in seconds, and show one recorded real PR run.
- **One-evening scope cap:** the config loader, an event matcher, **two agents** (diff reviewer, migration checker), PR-comment output and the ledger. SARIF, more agents and a UI are stretch goals.
- **Bonus:** run it on **its own repo**, so it produces criterion 03 evidence (second-model review) as it's built. This is the best fit for "SDG is standardising on Claude Code" and "influence how AI tools are used across the team".

### 2. Model Watch bot: dashboard spin-off 🟦 S
**Pitch:** lift AIDashBoard's OpenRouter catalogue diff into a standalone bot. It sends a daily Teams, Telegram or Discord post with new models, price changes, retirements within 30 days, and new stealth models, filtered by the families you watch.
- **Host:** a **GitHub Actions cron**, with SQLite committed as an artifact or to a data branch. There's no server at all, so it's genuinely free and the "rebuild from scratch" story is just fork, set a webhook secret, and done.
- **AI step:** optional, a one-line "why this matters to you" per item. Fine to skip.
- **Stretch:** generalise it into "watch any JSON endpoint" (URL, JSONPath, a rule, an alert). That's the snapshot, diff and alert engine as a reusable integration, which echoes Boomi from the spec.
- **Weakness:** it's quite close to what you've already built, so be upfront that the *patterns* were lifted.

### 3. Claude Code cost ledger: dashboard spin-off 🟫 S
**Pitch:** parse your local Claude Code session transcripts into SQLite and show tokens, cache hits, model, estimated cost per session, per project and per subagent, plus a "which model did which task" chart.
- **Meta win:** it produces your **criterion 02 cost evidence for this very interview**. You demo the app, and the app is the cost slide.
- **Prior art:** `ccusage` exists. The differentiator is per-subagent and per-model routing analysis against your CLAUDE.md routing rules ("did I actually use Sonnet for mechanical work?").
- **Risk:** the transcript format isn't a public contract, so pin a parser version and test against fixtures.

### 4. Guardrail hooks: a Claude Code policy pack and flight recorder 🟪 M
**Pitch:** an installable set of Claude Code **hooks** that (a) **enforce** team policy before a tool runs (block `push --force`, `reset --hard`, secrets in a `Write`, edits to `main`), which turns your CLAUDE.md git-safety rules into hard checks, and (b) **record** every tool call into SQLite, with a timeline page showing what the agent did, which files it touched, and where you overrode it.
- **Why it's interesting:** "the app" *is* the method. It's also a team-adoptable artefact (spec: "influence how AI tools are used across the team").
- **Zero cost:** no model at runtime.
- **Risk:** the hook payload format changes between Claude Code versions, and it's harder to explain to a non-technical panel member. Check the hooks docs before committing to it.
- *(If by "AI hook" you meant Claude Code hooks rather than CI, this is that idea. It combines well with #1.)*

### 5. Bank export categoriser 🟫 M
**Pitch:** drop in a bank CSV, deduplicate it, categorise with **rules first** and a local LLM only for unknown payees (cached, then promoted to rules once you confirm them), and see monthly charts.
- **Strengths:** a real chore (listed in the brief), a proper data model (transactions, rules, categories, import batches), and it's **easy to test**. It also gives a good "AI only where rules fail" story.
- **Note:** use synthetic or anonymised CSVs in the repo and demo, never real statements.

### 6. Bill splitter bot 🟫 S
**Pitch:** a Telegram or Discord bot. `/add 42.50 dinner @sam @jo`, `/balance`, `/settle`. It minimises the number of transfers needed to settle up.
- **Strengths:** small, very testable (settle-up maths), and a real bot integration. Hosted free with polling on your machine or a free tier.
- **Weakness:** dull to present, and there's no AI angle (which is fine).

### 7. Commute disruption digest 🟫 S
**Pitch:** each morning, check your routes (TfL is free with a key; National Rail Darwin needs registration) and post "on time" or "disrupted, here's the alternative" to Teams or Telegram. It stays silent on a normal day.
- **Strengths:** the brief's "front end over public data" plus "bot", and a GitHub Actions cron host again.
- **Weakness:** the demo depends on live disruption, so record a disrupted morning.

### 8. Game night picker 🟫 S
**Pitch:** sync your BoardGameGeek collection, then ask "5 players, 90 minutes, nothing too heavy". It ranks games and remembers what you played last time.
- *Suggestion only. Your repo names (BoardGameClubsUK, LookingForPlayers) hint at board games, and the brief says "choose something that reflects you". This needs to be a new build, not part of LookingForPlayers.*

### 9. Card price watcher 🟫 S
**Pitch:** a watchlist of cards, daily Scryfall price snapshots (keyless and free), and alerts on moves above X%. It's the snapshot, diff and alert engine applied to a hobby.
- *Suggestion only. CardTranslator and MPCFill suggest MTG, but I've only seen the folder names.*

### 10. Pattern repeat detective 🟪 M–L
**Pitch:** upload a photo of wallpaper or fabric. Autocorrelation finds the repeat, and it outputs the seamless tile, the repeat size, a 5-colour palette with nearest named colours, and a "this is a half-drop repeat" type label.
- **Why it's good for SDG:** it touches pattern and design directly, and it's a deliberate **"I chose not to use AI here"** story, because classic computer vision is cheaper, deterministic and testable.
- **Cautions:** use **your own photos**, not Sanderson product imagery (Q15). The computer vision is fiddly, so it might be L. Only do this one if the interview is on Tuesday.

### 11. Duelling reviewers 🟪 M
**Pitch:** feed a PR diff to two models (Claude and a local model), have each critique the other's findings, and show agreements and disagreements side by side.
- **Why:** criterion 03 asks for "a second model's review", and this makes that the product.
- **Big caution:** this is the section 6b pitfall, where **the AI becomes the whole project**. Better used as a *stretch agent inside #1* than as a standalone build.

---

## Fun picks: space and cooking

These draw on your own repos as source material. "Lifts from" means patterns or code you'd reuse **with disclosure** in a new repo.

### Can you build on ISS_Tracker?

**Yes as a source, no as the repo.** ISS_Tracker is a Blazor Server app on .NET (the spec's C# stack). It has services for TLE data (CelesTrak), position (wheretheiss.at), crew (open-notify), launches (Launch Library 2), APOD and space news, plus a `StationPass` model for flyovers. It has **no tests, no database and no CI**, and its history predates this exercise.

- If you extend the old repo, the panel can't tell your method from old work (Q9), and you inherit gaps you'd have to explain.
- **Better:** start a new repo and copy in `TleService` and the pass model as a documented "lifted from my ISS_Tracker" first commit. Then everything after that commit is visibly built with Claude Code, with tests, SQL and CI. That's an honest and strong story: "I reused my own code, here's the boundary."

| # | Idea | Flavour | Effort | Stack | Lifts from | Integration | AI step (zero cost) | Best criteria |
|---|------|---------|--------|-------|------------|-------------|---------------------|---------------|
| 12 | **ISS pass alerter: "look up now"** | 🟦 | **M** | .NET worker + Blazor + SQLite | ISS_Tracker (`TleService`, passes) | CelesTrak + Open-Meteo cloud cover, then Telegram/Teams | None needed | 01, 04 |
| 13 | **Where's the ISS? Guessing game** | 🟪 | **S** | Blazor or a static page + a small API | ISS_Tracker (position, map JS), VibeTheGame/codemash (game UI) | wheretheiss.at | None | 01, 04 |
| 14 | **Launch calendar feed** | 🟫 | **S** | .NET or Python + SQLite | ISS_Tracker (`LaunchService`) | Launch Library 2, then an `.ics` feed plus webhook reminders | Optional one-line summary | 04 |
| 15 | **ISS transit finder** (Sun/Moon photo planner) | 🟪 | **L** | .NET + SGP4 library + SQLite | ISS_Tracker (TLE) | CelesTrak + Open-Meteo | None | 01 |
| 16 | **Recipe box and shopping list** | 🟫 | **M** | .NET or Python + SQLite | RoleFindr (ingestion, dedupe, kanban), HotelFinder (filters) | Recipe sites (schema.org JSON-LD), list sent to Telegram/Teams | None. Parsing is deterministic | 01, 03 |
| 17 | **Sunday roast scheduler** | 🟪 | **M** | .NET or Python + SQLite | AIDashBoard (mobile-first UI) | Phone notifications (ntfy or Telegram) | Optional: a local LLM turns free-text steps into durations | 01, 03 |
| 18 | **Cookbook photo to recipe** | 🟪 | **M–L** | Python + Tesseract + SQLite | **CardTranslator** (photo, clean, OCR, LLM, export pipeline) | Image upload | Ollama extracts structured JSON, then schema validation | 01, 03, 02 |
| 19 | **Fridge raid: what can I cook?** | 🟦 | **M** | .NET or Python + SQLite | RoleFindr (matching and scoring), HotelFinder (wishlist filters) | TheMealDB (free test key `1`) | Optional substitutions from a local LLM | 01 |

### 12. ISS pass alerter: "look up now" 🟦 M
**Pitch:** subscribe a location. A background worker computes the visible ISS passes each day, checks **cloud cover** for that time and place (Open-Meteo, keyless), and only pings you on Telegram or Teams **if you'd actually see it**: "ISS in 10 min, rises WSW, max 62°, sky 15% cloud." The Blazor page shows upcoming passes and their status.
- **Why it's strong:** this is the space idea with the best rubric fit. It uses C#/.NET and SQL, joins three systems (TLE, weather, messaging), automates a real "I always miss it" pain, and runs as a scheduled worker. Pass maths and the visibility rules (sunlit station, dark observer, cloud threshold) are **very unit-testable**.
- **Host:** a container on a free tier, or a GitHub Actions cron for the alert part.
- **Scope cap:** one location per subscriber and one channel (Telegram). Multi-user is a stretch goal.

### 13. Where's the ISS? Guessing game 🟪 S
**Pitch:** a GeoGuessr-style game. You see a blank globe, guess where the ISS is right now, and score by great-circle distance. Then the reveal animates the real position and ground track. Five rounds, a daily streak, and a leaderboard in SQLite.
- **Fun factor:** high, a great 30-second demo opener, and it covers the brief's "game or quiz" idea. It's small and testable (scoring maths), and the live data makes every round different.
- **Weakness:** it's lighter on the "automation and integration" story in the spec.

### 14. Launch calendar feed 🟫 S
**Pitch:** subscribe in Google or Outlook to an `.ics` feed of upcoming launches that **updates itself** when launch dates slip (they always do). It also posts a webhook reminder at T-1h.
- A neat, boring integration: two systems talking, with change detection (the AIDashBoard snapshot and diff pattern again).
- **Caution:** Launch Library 2's free tier is rate-limited, so cache aggressively. That's a good criterion 01 talking point.

### 15. ISS transit finder 🟪 L
**Pitch:** finds when the ISS will cross the face of the Sun or Moon as seen from near you (within a drive), for photographers. It needs precise SGP4 propagation and a precise observer position.
- The coolest idea here, but **probably too big for Thursday**, and accuracy is hard to verify. Park it unless the interview is Tuesday and it really excites you.

### 16. Recipe box and shopping list 🟫 M
**Pitch:** paste a recipe URL and it reads the page's **schema.org `Recipe` JSON-LD** (most recipe sites publish it, so **no AI is needed**). Plan the week, then get **one merged shopping list** with units normalised ("200 g + 1 cup flour"), grouped by supermarket aisle and sent to Telegram.
- **Strengths:** a real data model (recipes, ingredients, units, plans), and unit merging is a meaty, testable problem. It's also a clean "I chose not to use AI here, the structured data was already there" story.
- **Lifts from:** RoleFindr's ingestion, dedupe and storage pattern.

### 17. Sunday roast scheduler 🟪 M
**Pitch:** pick 3–4 recipes (roast, potatoes, veg, gravy) and a **serve time**. It back-schedules every step around oven and hob capacity ("one oven at 200 °C"), shows a Gantt view, and pushes a phone notification at each step: "17:05, potatoes in, oven to 220."
- **Why it's fun:** it's a real scheduling problem (critical path plus resource constraints), very testable, demos beautifully, and you'll actually use it on a Sunday.
- **AI step:** optional. A local LLM can turn "roast for 1 hr 20, rest 30 min" into structured durations, falling back to manual entry.
- **Risk:** keep the solver simple (backward scheduling with resource conflicts), not a general constraint solver.

### 18. Cookbook photo to recipe 🟪 M–L
**Pitch:** CardTranslator's pipeline pointed at cooking. Photograph a cookbook page or a handwritten family recipe, then clean, OCR, have a local LLM extract **structured JSON** (validated against a schema and retried on failure), and save it to the recipe box. Bonus: translate foreign recipes, which is CardTranslator's original use.
- **Strengths:** a real AI-enabled app ("building AI-enabled applications" is in the spec) with a zero-cost local model and a good validation and eval story. It reuses a pipeline you've proved before.
- **Cautions:** OCR quality varies a lot, so bring tested sample photos. The AI is a large part of this project, so lean on the schema validation and tests to keep it engineering-first. Pairs with #16 as its "import from photo" feature.

### 19. Fridge raid: what can I cook? 🟦 M
**Pitch:** keep a pantry list (quick add, plus "use by" dates). It ranks recipes from TheMealDB, or your own box (#16), by the percentage of ingredients you already have, and boosts dishes that **use up what's expiring**. A local LLM optionally suggests substitutions.
- **Strengths:** a fun, daily-use idea with scoring logic that's easy to test. TheMealDB's test key costs nothing.
- **Weakness:** TheMealDB's free catalogue is small, so it's better with #16's own recipes.

---

## Recommendation (first pass, superseded)

The method matters more than the app (brief p3, p4), so rank by **how much rubric evidence an idea produces cheaply**, not by novelty. A boring idea with a strong integration, CI and rebuild story beats a clever one you can't finish.

1. **#1 Agent Gate (M).** This is the strongest match for the role and for SDG standardising on Claude Code. It reviews itself, so criterion 03 evidence comes for free, and the cost ledger covers 02. Main risks: the runtime-cost answer (use replay mode plus Ollama) and the prior-art question (have the differentiator ready). Keep it to two agents.
2. **#2 Model Watch bot (S).** This is the safe fallback. It's keyless, cron-hosted and free, with a trivial rebuild from scratch, and you already know the domain. Good if the interview lands on Thursday.
3. **#3 Cost ledger (S)** as a **companion**, not the main build. Even a script version gives you hard criterion 02 numbers for the presentation. It also fits naturally as the ledger inside #1.

**If you'd rather build something fun (you'll present it better if you enjoy it):**

- **#12 ISS pass alerter (M)** is the best fun pick on the rubric. It uses .NET and SQL (the spec's stack), integrates three systems, automates a real pain and is very testable, and the reuse from ISS_Tracker is an honest, disclosed head start. Open the demo with #13's guessing game as a 30-second hook if time allows.
- **#17 Sunday roast scheduler (M)** is the best cooking pick. It's a real algorithm, fully testable, and needs no AI dependency, so the "where AI doesn't add value" answer comes ready-made. **#16** is the solid boring cooking alternative.

**Suggested plan if it's Thursday:** build #1 at its minimal scope, reuse #3's parsing for the cost slide, and keep #2 in your back pocket in case #1 hasn't converged by the end of evening 2.
