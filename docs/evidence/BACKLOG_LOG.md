# Backlog log: breaking down ProMoq and settling the design (9 Dec 2026)

**Purpose:** evidence for criteria **01 (engineering decisions)**, **02 (working with the agent)** and **03 (review and quality)**. It records how Matt turned the ProMoq idea into a board-style backlog, the decisions he made and why, what Claude contributed or challenged, and what was caught along the way.

**Session:** one Claude Code session, Opus 5.5 at medium effort as orchestrator. `/cost` shows only Claude models (`claude-opus-5-5`, `claude-haiku-5-5`, `claude-fable-5-2`), so the whole session ran on Claude. **No application code yet.** Output: the backlog, config, stack docs and a secret-scan upgrade (PRs #4 and #5).

---

## How Matt directed the work

| # | Matt's direction (paraphrased) | What Claude did | Decision and who made it |
|---|---|---|---|
| 1 | "Break down the ProMoq idea as an Azure DevOps board: epic, feature, story with acceptance criteria. It's for show, but the criteria are for tests and my review. Keep it simple: it's an afternoon." Set the core requirements: a Claude API key for the RAG, retrieval across several uploads, and an end-of-exam review linking each answer to its source, **possibly several sources per question, to show off the lookup** | Read the repo and spec first, then asked the advisor before writing. Wrote `BACKLOG.md` with Given/When/Then criteria, an out-of-scope list and a build order | Structure and requirements: **Matt**. Breakdown: Claude |
| 2 | **D1: "Semantics are important for this application"**, so pgvector with Voyage AI embeddings | Claude had recommended Postgres full-text search (no extra key, deterministic). It had checked first that **Claude has no embeddings endpoint**, so any semantic option needs a second provider. Then verified Voyage's current model from its docs (`voyage-4`, 1,024 dimensions) rather than from memory | **Matt overrode Claude's recommendation**: retrieval quality is the point of the demo |
| 3 | **D2: Claude generates and validates, but validation stays simple.** Once a question exists its answer is fixed, and references are created with the question, "so even after the test no more AI is needed" | Rewrote E3 so everything is stored at generation time, with code checks plus one yes/no Claude check. Added a criterion that a test fails if either provider is called while sitting the exam | **Matt**. It also makes the exam free to serve and impossible to hallucinate during the demo |
| 4 | **D3: random spread, no exam catalogue.** "Pulling in exams is additional work for an example project" | One fixed format (single best answer, 4 options). Random seed passages across all documents, then a semantic search across every document from each seed, which is what produces multi-source questions | **Matt** (scope). Seed-then-search design: Claude |
| 5 | **D4: no deletion.** "I don't want open errors where I can help it" | Dropped the delete story. Added "source removed" handling and a global error boundary with ProblemDetails | **Matt** |
| 6 | **D5: separate interfaces** for generation and embedding, so providers can change | `IQuestionGenerator` and `IEmbeddingProvider`, each with a Fake, and a fail-fast start-up check for missing keys | **Matt** |
| 7 | **D6: treat uploads as untrusted**: prompt injection, SQL injection, malicious files, size and type. PDF only | A dedicated story: PDF identified by its first bytes (not the extension or declared type), size and page limits, hostile file names, original file not kept. A separate prompt-injection story: passages only inside delimited data blocks, output checked against the schema and the cited sources | **Matt**. Mechanisms: Claude |
| 8 | **D7: marking is deterministic**: "I already answered" | Marking is a plain comparison with the stored answer | **Matt** |
| 9 | **D8: test stack**, adding an **AI evaluation suite** against the real providers (retrieval, accuracy, citation validity, ambiguity, prompt injection) | Made the suite run on demand, never in CI by default, because it spends money; results go to `docs/evidence/` | **Matt**. Run-on-demand: Claude |
| 10 | **D9: stack** (.NET 10, Blazor Interactive Server, Fluent UI + Tailwind, EF Core + Npgsql, Postgres + pgvector, Claude + Voyage, Compose). "Avoid bloat; it needs to run and compile" | Updated the stack tables in `CLAUDE.md` and `README.md` and disclosed Voyage AI as a non-Claude runtime tool, as the repo rules require | **Matt** |
| 11 | "Put named fields in the template and my `.env` so I can populate them myself" | Added `LLM_MODEL`, `EMBEDDING_PROVIDER`, `VOYAGE_API_KEY`, `VOYAGE_MODEL` and `EMBEDDING_DIMENSIONS` to `.env.example` and `compose.yaml`. Appended them to `.env` **without opening it**, so the existing database password never appeared in the session | Fields: Matt. Method: Claude |
| 12 | "Keep FluentAssertions, drop Postman." Kubernetes "is a placeholder to demonstrate how I would go about deploying; I never will" | Removed Postman and Newman from the stack, the agents and the review skills. Kept the setup log's history and noted the drop there | **Matt** (cutting bloat) |
| 13 | **"Secret scan should be earlier than the PR, as the secret is already in source control even if removed"** | Agreed with the risk and showed the scan already runs at commit time; the PR check is the backstop. Named the real gap: a commit made without the hook reaches GitHub on push before CI. Offered GitHub push protection (server-side, a hard gate) or a pre-push scan | **Matt's challenge was right in principle**; he chose push protection |
| 14 | "Do 1" (push protection) | Checked the repo before changing it: **push protection was already on** (the default for public repos), so nothing was changed. Then found that our own scanner had no Voyage AI rule | Claude checked before acting |
| 15 | "Add a more generic pattern for secret catching, and include Voyage AI" | Voyage doesn't publish its key format, so two rules: a `pa-` prefix and any `voyage…key` setting with a value. Added five more vendor formats, Bearer tokens and a generic high-entropy check, with tests for catches and for look-alikes | **Matt**. Rules: Claude |
| 16 | "Close off, merge and document this chat and my decisions; only token cost" | Fresh reviews of both PRs before merging (repo rule), this log, token usage only | **Matt** |

## Where Claude challenged or added
- **Didn't pick the retrieval method quietly.** The advisor's first point was that retrieval shapes the whole backlog, so it went in as a flagged decision with options. Matt then chose differently from Claude's recommendation (direction 2).
- **API facts checked, not recalled.** The `claude-api` skill confirmed there's no Claude embeddings endpoint, and that Claude's citations feature can't be combined with structured output. So source links come from passage IDs that the server checks against what it actually retrieved.
- **Many-to-many sources.** The original spec had one source per question; Matt's "may be multiple sources" became a many-to-many link, plus a demo-data story with two overlapping documents so at least one question visibly cites both.
- **Behaviour-first acceptance criteria.** Criteria describe what the system does, so they hold whichever provider is used and run deterministically with the Fake providers.

## What testing and review caught
| Caught by | Problem | Fix |
|---|---|---|
| **The secret scan, on Claude's own commit** | A Voyage test value was written out in full in the test file, and the existing credential rule blocked the commit | Assembled at runtime like the other test fakes |
| Claude's look-alike test | The generic check flagged an EF migration name (`2026…_AddPassageEmbeddingsAndQuestionSources2`) | CamelCase identifiers skipped |
| Full-tree scan of `dev` and the backlog branch | Checked that the new rules don't flag anything already in the repo | Clean |
| Fresh reviews of PRs #4 and #5 | See below | |

### Fresh reviews before merging
Two fresh `fullstack-developer` reviewers (Opus, medium), each briefed only with the PR diff command, the PR's one-line purpose and the findings format. **Both: approve with fixes.** Findings as reported, all fixed at Matt's direction ("fix them all then merge"):

**PR #4 (backlog, config, this log)**
| Severity | Finding | Fix |
|---|---|---|
| medium | `EMBEDDING_DIMENSIONS` looks editable, but the migration fixes the vector size; 512 would make every document fail to embed with no clear cause | New criterion in S1.2.1: the app refuses to start if the two differ, naming both values |
| low | The Kubernetes skeleton has the embedding provider but no secret for the Voyage key, and no model or dimension settings; its README is stale | Secret, environment wiring, ConfigMap and README updated |
| low | `CLAUDE.md` says "LLM provider always mocked", which contradicts the new real-provider eval suite | Both providers Fake or mocked in tests; real only in the eval suite |
| low | The CI story leaves out the Tailwind and Docker image builds, the real "how it runs" path | Added to S6.2.5 |
| low | This log's placeholder would be merged as is | This section |
| note | Fluent UI and Tailwind are two styling systems; say which owns what | Fluent UI owns components and theming, Tailwind only layout and spacing |

**PR #5 (secret scan).** The reviewer tested the scanner rather than reading it: a throwaway repo for false positives, and **20,000 generated random keys per length** for misses.
| Severity | Finding | Fix |
|---|---|---|
| medium | The Voyage setting-name rule blocks ordinary C# such as `var voyageApiKey = configuration["Voyage:ApiKey"];`. Claude's own negative test passed only because its value was one character too short | The value must contain a digit and stops at `.`, `[` and `(` |
| medium | **The generic check missed 10–26% of truly random keys** (26% at 64 characters): Claude's "3 digits" and CamelCase filters, added to avoid false positives, also dropped real keys | One digit is enough; CamelCase is skipped only when words make up half the value. The reviewer measured 5.2%, 0.56% and 0.04% misses at 32, 40 and 64 characters after the change |
| low | Upper-case placeholders (`Bearer YOUR_API_KEY_HERE…`) are flagged | Placeholder words matched in any case |
| low | The word `integrity` anywhere on a line switched the generic check off for the whole line | Only the hash or data URI itself is skipped |
| note | No positive test for the Azure rule; the `pa-` rule could match long hyphenated names | Test added; the `pa-` rule now needs a digit |

**The improved check then caught Claude again:** a 32-character half of a fake test key tripped the fixed generic check, and the commit was blocked until the value was split smaller.

**Lesson:** Claude's tests checked the cases Claude had in mind, such as a migration name. The reviewer measured the miss rate across random keys and tried real C# configuration code, and both found what Claude's tests couldn't. The same pattern shows up in the setup log.

### Re-checks by new fresh reviewers
Each set of fixes went to a new fresh reviewer, briefed with only the fix commit's diff and its commit message.

**PR #4: approve.** Three low findings, all fixed:
- The Kubernetes secret references weren't optional, so an existing kind setup without a Voyage key would fail to start even with the Fake provider. Fix: `optional: true`. The spec (S1.2.1) requires the app, once built, to stop at start-up when a real provider has no key, so the check moves into the app.
- The dimension check didn't say what happens on a fresh database before migrations run. Fix: the acceptance criterion now checks against the size declared in the EF model.
- One sentence was unclear. Reworded. A note about documenting the new settings in the README was also done.

**PR #5: approve with fixes**, found by trying inputs:
| Severity | Finding | Fix |
|---|---|---|
| medium | Claude's fix for line-wide skips stripped "to the next space", and **minified JSON has no spaces**, so a key after an integrity hash on the same line was still hidden | Strip only the base64 characters of the hash or data |
| low | Short code values with a digit (`voyageKey = settings2.Key;`) were still flagged | 20+ characters, also stops at `)` and `;` |
| low | A docs slug with a digit (`pa-…-v3`) was flagged, and a digit-free key was missed | The `pa-` rule now needs mixed case, which slugs never have |
| note | `bearer` in lower case wasn't matched | Fixed |

**Final bounded re-checks** (scoped to the latest fix commit only):
- **PR #4: approve with fixes.** Two low wording points. This log had described the start-up checks as if they already existed; they are acceptance criteria, and the app isn't built yet. The config table and the criterion also named different sources for the vector size. Both reworded.
- **PR #5: approve with fixes.** It confirmed the minified-JSON fix works and that long data URIs still pass. Two low points: lower-case `bearer` flagged prose such as "bearer authentication/authorization", and upper-case `BEARER` was missed. Fixed: any case of the scheme, but lower case needs a digit in the token. Tests added; 105/105 pass and full-tree scans are clean.

These last two small fixes were checked by tests, not by another fresh review. Matt had directed "fix them all then merge", and each round's findings were shrinking (medium → low → wording).

**Lesson:** Claude's first fix for a finding had its own gap (minified JSON). That's why the repo rule sends fixes to another fresh review instead of trusting the author's tests, which passed every time.

## Session token usage (`/cost`, before the closing reviews)
| Model | What it did | Input | Output | Cache read | Cache write |
|---|---|---|---|---|---|
| `claude-opus-5-5` | Main session: reading, backlog, config, scanner, tests | 2.3k | 45.7k | 6.6M | 180.4k |
| `claude-haiku-5-5` | 2 documentation lookups (Voyage models, Voyage key format) | 1.5k | 2.4k | 10.0k | 26.7k |
| `claude-fable-5-2` | 1 advisor review before writing the backlog | 67.8k | 3.8k | 0 | 0 |

97% of the main session's input came from the prompt cache. The two closing reviews ran after this snapshot.
