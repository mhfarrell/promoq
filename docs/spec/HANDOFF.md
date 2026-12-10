# Handoff: where ProMoq is

Read this first in a new session, then `docs/spec/BACKLOG.md` for the stories and `CLAUDE.md` for the rules.

## Update (10 Dec 2026): E6 apart from CI
**Merged to `dev` (each PR had an independent review):**

| PR | What | Story |
|---|---|---|
| #32 | Licensed demo documents (`demo/`: a Gray's 1918 brachial plexus extract and the Wikipedia article as text only, with licences and rebuild scripts) | S6.1.1 |
| #33 | Library restyle | S6.3.1 |
| #34 | E5 follow-ups: prerender state handoff, capped at 12 KB under SignalR's 32 KB limit (bigger pages still load twice) | — |
| #35 | AI eval suite: gated by `PROMOQ_RUN_AI_EVALS=1`, with a free Fake dry run; deep review plus a deep re-check | S6.2.4 |
| #36 | Playwright E2E suite: 11 tests covering AC1/AC2, C2's keyboard path, 360px, and back from a source | S6.2.3 |

A browser check on `dev` (port 8090, Fake providers) passed:
- the Library restyle
- the results table and review badges
- "Back to question n", which reopens that question

## Paused (Matt, 10 Dec 2026, before his interview): pick up here
1. **PR #35 re-check fixes (do these first).**
   - Matt merged #35 before these fixes, overriding the team lead's merge condition.
   - Apply the team lead's re-check fix list with one fresh `tester` (opus medium):
     - R1: unit-test `ContextPassagesAsync`
     - RC2: interleave the context passages
     - RC1: write context passages as `<context_passage>` with no id
     - RC3 + R2: make the dry run assert that the 4 deterministic checks pass, and their `MinSample` values
     - RC4: narrow a comment
     - R3: correct the PR text
   - Exact steps: "Re-check" section of `docs/evidence/reviews/2026-12-10-pr35-ai-evals.md`.
   - No further review round under the cycle cap. Work on a new branch from `dev`.
2. **H2: make the dry run prevent paid calls** by registering the Fakes and stub judge directly in `ForDryRun`. Deferred follow-ups: C5 (served models), C4 (seed-to-related probes), and C3 (an upper bound on probe matches). All are under E6 in `BACKLOG.md`.
3. **The paid AI eval run (S6.2.4, and the proof of S6.1.1 AC1).**
   - Matt approved one run, about 17–29 Claude calls.
   - First the free dry run: `dotnet test tests/ProMoq.AiEvals --filter "FullyQualifiedName~DryRunTests"`.
   - Then `PROMOQ_RUN_AI_EVALS=1 dotnet test tests/ProMoq.AiEvals --filter "FullyQualifiedName~AiEvalTests"`, with the keys in user-secrets.
   - The report goes to `docs/evidence/ai-evals/`. S6.2.4 isn't done until it exists.
4. **S6.2.5 CI:** Matt is doing it.
   - When it lands, update CLAUDE.md's Delivery row.
   - E2E needs `playwright.ps1 install chromium` and carries `[Category("E2E")]`.
   - The AiEvals `DryRunTests` and the integration tests need Docker.
5. **The prerender double load for large pages:**
   - #34 hands over only state under 12 KB.
   - Going further means raising the SignalR hub limit (a DoS trade-off) or handing over a server-side cache key. That's Matt's call.
6. **NU1903:** a high-severity advisory on `Microsoft.Extensions.Validation` 10.0.15, from ASP.NET Core Forms. Bump it when a patch ships.
7. **`Prep/GreysAnatomy.pdf`:** its author metadata holds Matt's name, and it's in a public repo. The `demo/` extract is clean.
8. **Smaller follow-ups:**
   - **From PR #27:** embedding resume, and the sticky 429 limits.
   - **From PR #29:** the F2 stale row.
   - **From the E2E review:** prove BackFromSource fails without its fix.
   - **A `/learn` pass** on this session's digests.
   - **The E6 build log** (`docs/evidence/E6_BUILD_LOG.md`) wasn't written. The review evidence for #35 is complete, and #32–#34 and #36 have their reviews recorded in the PR comments.

---

*Below: the 9 Dec 2026 handoff, kept for history.*

## State
- **Branches:** `dev` is at `5e02ee8` with E1–E5 merged (PRs #7–#19), plus the setup PRs #20 and #21. `main` hasn't been updated: Matt merges `dev` into `main`.
- **Built:**
  - upload and processing (E2)
  - retrieval and generation with validation (E3)
  - sitting and marking (E4)
  - results and source review (E5)
- **Not built (E6):**
  - demo data (S6.1.1)
  - the CI .NET build and test job (S6.2.5)
  - the Playwright end-to-end test (S6.2.3)
  - the AI evaluation suite (S6.2.4)
- **Tests:** 482 unit and 117 integration tests pass locally (as of `5e02ee8`). CI runs only `secret-scan` and `hook-tests`.

## Real-provider check (9 Dec 2026, evening)
A live run with real keys on a separate Compose project, `docker compose -p promoq-real`, on port 8091:
- **Voyage:** two Gray's 1918 brachial-plexus extracts (10 and 12 pages) gave 33 passages, all embedded with `voyage-4`.
- **Claude:** a 5-question mock was generated, and all 5 passed the validation check. It used about 24k input and 2k output tokens.
- **Sit and review:** sitting, marking (4/5), the review page and the source links all worked.
- **The first Claude run failed with 400s** because the Anthropic account had no credit. Matt then added $10.
- **No question cited both documents.** The extracts were consecutive pages of one chapter, so they don't overlap. The cross-document demo needs S6.1.1's Gray's chapter plus the Wikipedia "Brachial plexus" article.

**Running locally:**
- Port 8090: the default project with Fake providers (`WEB_PORT=8090`, because 8080 is taken by another project).
- Port 8091: `promoq-real`, with real providers. Remove it with `docker compose -p promoq-real down -v`.

## Worth fixing, roughly in priority order
1. **Large uploads fail on a Voyage account without a payment method.**
   - **What happened:** Harrison's (4,273 pages) failed on 8091 with "Embedding failed, so no passages were kept". Voyage answered 429, because without a payment method its limits are 3 requests and 10K tokens a minute. Our pacing defaults to tier 1 (2,000 requests and 8M tokens a minute), so batches burst, 6 attempts ran out, and the whole document was discarded.
   - **Fixes:**
     - (a) Matt: add a payment method at dashboard.voyageai.com, or set `VOYAGE_REQUESTS_PER_MINUTE=3` and `VOYAGE_TOKENS_PER_MINUTE=10000`. At 10K tokens a minute a whole textbook would take many hours.
     - (b) Code: on a 429, keep the pages already embedded and pause or resume, instead of failing the document. Show a plain reason such as "the embedding service is rate-limiting this account", not the generic text.
     - (c) Detect Voyage's "no payment method" message and say so.
   - **Licensing:** Harrison's is a copyrighted 2025 textbook. That's fine as a user's own study material, but it must not be used in the demo, the evals or committed evidence (CLAUDE.md: only Gray's 1918 or Wikipedia).
2. **Claude API errors are logged as a bare status.** The 400 for "credit balance too low" only showed as "status 400", and the mock's failure text pointed at the key, model and effort settings. Log Anthropic's error type and message (API text, never model output), and give the user a message about billing or credit when that's the cause. `AnthropicQuestionGenerator.SendAsync`.
3. **Document deletion: done in PR #29** (S2.3.1, D4 reversed). Follow-ups deferred by its review (`docs/evidence/reviews/2026-12-10-pr29-document-deletion.md`):
   - **F2:** a list refresh that started before a delete can show the deleted row for one more refresh; the next poll removes it.
   - **C1:** deleting a document while a mock generates is accepted under D4 (its questions show "source removed"), but the mock can end Failed with the generic "none generated" text, or Ready with sources already gone. **Accepted as a known limitation (Matt, 10 Dec 2026).** A possible later fix: `SavePassedAsync` rejects a question whose cited passages are all gone.
   - **C2:** the delete dialog's keyboard path (Cancel focused on open, Escape deletes nothing, focus returns) was checked by hand in a browser on 10 Dec 2026 (see the evidence file). Add it to S6.2.3 when the E2E project lands.
4. **UI spruce-up.** The pages work but look rough. Keep Fluent UI for components and theme, and Tailwind for layout only. Candidates:
   - a real Home page (what ProMoq does, with Library, New mock and Results as next steps)
   - Library as cards or a table with status badges and progress
   - consistent page headers and spacing
   - the generating view
   - the results list as a table
   - the review page's ✔/✘ as Fluent badges
   Check at 360px in the same pass (that closes the 360px follow-up in `BACKLOG.md` under E6, finding F4 of the E5 review). Give it to `ui-developer`, one page group per agent.
5. **E5 review follow-ups, already in `BACKLOG.md` under E6:** focus after "Try again", the prerender double load, the 360px check, and returning from a source losing your place in the review. The last one matters most for the demo.
6. **A weak citation seen in the live run.** Q1 and Q3 both cited the same page-10 passage, which may not support Q3 (the long thoracic nerve's roots). The citation-validity check in the AI eval suite (S6.2.4) is meant to catch this. Also, the excerpt is the first 160 characters of a passage, which often isn't the cited fact (a contrarian hunch from PR #19).
7. **E6 as planned:** demo data (S6.1.1), the CI .NET job (update CLAUDE.md's Delivery row when it lands), the Playwright end-to-end test, the AI eval suite (results to `docs/evidence/`), and a `/learn` pass at the end.

## Working notes
- Contracts first (shared constants, DTOs, a stub DI registration), then one agent per feature in hand-made worktrees. This worked for E4 and E5 with no merge conflicts.
- Deep review now sizes the tester count by UI and .NET lines only (PR #21).
- Real-provider runs cost money: confirm with Matt before running them, and keep them small. A 5-question mock costs a few cents.
