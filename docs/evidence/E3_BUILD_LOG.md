# E3 build log: Question generation (9 Dec 2026)

Branch `feat/e3-question-generation`, from `dev` at `fe5b7f3`.

## Decisions
| When | Decision | Why |
|---|---|---|
| Start | **Q6 default: filter, don't re-embed.** Passages record the provider, model and dimensions that embedded them (`Passages.EmbeddingModel`, `EmbeddingOptions.ModelKey`). Retrieval returns only passages matching the active key. Passages from before E3 have no key, so they're never retrievable. After a provider or model switch, New mock shows how many questions are possible (S3.1.2 AC2), and the reset is `docker compose down -v`. Matt can overrule this | Meets S3.1.1 AC4 with no re-embedding job. No AC requires re-embedding |
| Start | **Search uses the seed's stored vector**, not a fresh `Query` embedding of the seed text | The seed is a stored passage, so re-embedding it costs a Voyage call per question and adds nothing. A deliberate deviation from D1's "searches with `query`", which fits a user's free-text search (none in scope) |
| Start | **Question sources have no foreign key to passages** | D4 and S5.1.2 AC3: a missing passage shows "source removed" instead of the reference being lost. The schema is fixed once the migration is applied |
| Start | **The Claude check lives on `IQuestionGenerator`** (`CheckAsync`), with no third interface | D5 names two provider interfaces; the Fake always passes, and tests mock a failing check |
| Start | **Seeds are shuffled in code** with an injected `Random` | `ORDER BY random()` can't meet the repeatable-selection AC (S3.1.2 AC3) |
| Start | Migration named `AddMocks`, not `AddMockGeneration` | The longer generated ID (timestamp plus `AddMockGeneration`) tripped the secret scan's high-entropy rule. The shorter name avoids the false positive without an allow marker |

## Plan and orchestration
- **Main session (opus):** orientation, an advisor check, and the contracts commit `1d78ce5`. It holds the entities, the one migration (`AddMocks`: `Passages.EmbeddingModel`, `Mocks`, `MockQuestions`, `MockQuestionSources`), `IQuestionGenerator.CheckAsync`, `IPassageRetriever` and `IMockGenerator`.
- **Four agents in parallel,** each in a worktree created by hand at `1d78ce5` (E2 lesson), with a pre-flight HEAD check, one feature each and separate file ownership:

| Agent | Branch | Model, effort | Why | Scope |
|---|---|---|---|---|
| dotnet-developer | `feat/e3-retrieval` | opus medium | Data access inside one component | S3.1.1, S3.1.2; `EmbeddingModel` stamp and filter |
| dotnet-developer | `feat/e3-claude` | opus xhigh | The prompt-injection boundary (security) | `AnthropicQuestionGenerator`, prompt builder, S3.2.2, the S3.2.3 check |
| dotnet-developer | `feat/e3-pipeline` | opus xhigh | Background job, concurrency, data integrity | Orchestration, code checks, retry and skip, storage, counts, recovery |
| ui-developer | `feat/e3-ui` | opus medium | One page | `/mocks/new`: count, Generate, progress (S3.2.4) |

## What happened
- **All four worktrees started at the right base.** Each agent's HEAD check passed. The hand-made worktrees fixed E2's stale-base problem.
- **Retrieval** (`feat/e3-retrieval`, 34 tool calls).
  - `PassageRetriever`: Pgvector `CosineDistance` to the seed's stored vector; the seed first, then at most `MaxRelated` (6) others, never the seed again; seeds shuffled with the injected `Random`.
  - `RetrievablePassages` now takes the active `ModelKey`, and `DocumentProcessor` stamps it.
  - The AC1 test vectors were chosen so that only cosine ranking (not Euclidean or inner product) gives the expected order.
- **UI** (`feat/e3-ui`, 47 calls).
  - `/mocks/new`: the count of possible questions, a bounded count input, Generate, polling progress "n / N ready" in an `aria-live` status region, and the mock ID in the URL (`?mock=`) so a refresh resumes.
  - Finished states: "Start mock" (to `/mocks/{id}`, built in E4), the "8 of 10 passed" message, Failed with a reason, and Try again.
  - It uses native `<input type=number>` and `<progress>`, following Library's precedent.
- **Pipeline** (`feat/e3-pipeline`, 88 calls).
  - `MockGenerator`, `MockBuilder` (the orchestrator), `MockQueue` with a hosted worker, `MockStore`, `QuestionValidator`, and startup recovery (Generating becomes Ready if anything passed, otherwise Failed).
  - Parallelism defaults to 3. Each question `Number` is assigned in one transaction that increments `PassedCount` under the mock row lock, so numbers are unique and gap-free.
  - Counting: every seed ends as exactly one of Passed or Rejected, and Generated counts seeds that produced any output.
  - Retries: a generation exception or failed code check gets one shared retry; a check "no" is discarded with no retry; a check exception is retried once.
- **Claude client** (`feat/e3-claude`, 137 calls; over the 50-call guide).
  - Official `Anthropic` SDK 13.18.0 via `client.Beta.Messages`, with structured output (`output_config.format`), effort set explicitly (`LLM_EFFORT`, default `medium`), and server-side refusal `fallbacks: "default"`. It sends no temperature, thinking setting, forced tool choice or prefill.
  - A refusal, `max_tokens`, an API error or a timeout throws `QuestionGenerationException`, and the pipeline retries once.
  - SDK transport retries (`Llm:MaxRetries` = 2) apply only to 408, 409, 429 and 5xx, and are separate from the AC's one retry.
  - Prompts: an untrusted-material system rule, and passages only inside delimited blocks with `& < >` escaped, so a passage can't close its block.
  - Hardening: the base URL is pinned (this machine sets an empty `ANTHROPIC_BASE_URL`), SDK telemetry is off, the SDK never reads `ANTHROPIC_API_KEY` from the environment, and headers are redacted from HttpClient logs. `QuestionCheck.Reason` is fixed text, never model output.
- **Merge.**
  - `Program.cs` had one conflict (both registrations kept).
  - The pipeline's temporary throwing `IPassageRetriever` placeholder was removed once `AddRetrieval` was in.
  - The prompt's length limits now come from `QuestionValidator`, so there's one source of truth (stem 2,000, option 500, explanation 4,000; structured outputs don't support `maxLength`).

## Verification
| Check | Result |
|---|---|
| Unit tests on the merged branch (`dotnet test tests/ProMoq.UnitTests`) | 322/322 pass |
| Integration tests on the merged branch (`dotnet test tests/ProMoq.IntegrationTests`, Testcontainers, Tailwind built) | 90/90 pass |
| `docker compose -p promoq-e3 up --build` (`WEB_PORT=8090`), Chrome, Fake providers | Two original 6-page PDFs on the brachial plexus, worded differently, went *Ready* (12 passages, all stamped `Fake`). New mock showed "up to 12 questions possible". Generating 10 showed "0 / 10 ready" in progress, then "10 / 10 ready" and "Start mock". Database: mock Ready with 10 requested, 10 generated, 10 passed and 0 rejected; questions numbered 1–10; each cites 2 passages, and 4 of them cite passages from both documents |
| After the review fixes (`0b815ea`, merged branch) | Unit 347/347, integration 93/93 pass |
| After the re-check fixes (`6bd9657`) | Unit 347/347 (rerun after the last test-helper tweak). The fix agent ran integration 93/93 on `5bd4128` |
| Live Claude call | **Not run.** No key used. The real API hasn't yet been shown to accept the schema, `fallbacks: "default"` or the effort values. That needs a manual smoke test with a key, or the E6 eval suite |

## Known limits, accepted or carried forward
- **No vector index.** The cosine query does a sequential scan over usable passages. That's fine at textbook scale (about 40k rows); an HNSW index needs its own migration.
- **A zero vector gives a NaN similarity.** pgvector's cosine distance on a zero-norm vector is NaN, and `EmbeddingChecks` doesn't reject zero vectors. Voyage doesn't return them.
- **Generate needs at least 5 possible questions.** Because the minimum is 5, a library with 1–4 usable passages disables Generate as well as an empty one. That's stricter than S4.1.1 AC2's "no Ready documents" wording.
- **Worst-case wait per question.** It can reach up to 12 × 300 s (about 60 min) per question: 3 SDK attempts per call, up to 2 generate and 2 check calls.
- **S3.2.4 AC2 is partial** until E4 adds `/mocks/{id}`.
- **S3.2.2 AC2's model half** waits for the AI evaluation suite (E6).
- **F8: no cap on queued mocks.** Use an in-process guard on `MockQueue` with S5.1.1.
- **C3:** set k8s `strategy: Recreate` for E6.
- **F1 rider:** a settle write that throws leaves the mock Generating until restart.
- **F6 rider:** one repeatable store error still cancels the remaining seeds.
- **H1:** cross-document retrieval may be crowded out by a seed's own neighbours; measure it in AiEvals.
- **H2:** the seed isn't required among the citations, so questions can drift to clustered neighbours.
- **H3:** a max_tokens cut-off is retried with the same budget, so the failure is billed twice.
- **H4:** no filter on seed quality, so index pages and captions can become seeds.
- **H5:** no live call has run, so the fallback beta is unverified.
- **Recommended live smoke test:** one 5-question mock with real keys before E4 relies on Claude output. Record whether the API accepts the schema, effort and fallback beta, the spread of correct-answer positions, the share of questions citing the seed, and any max_tokens stops.
- **C2: done (Matt, 9 Dec 2026).** S3.2.3 AC5: options are shuffled with a seeded permutation after the code checks and before the Claude check, and the correct index is remapped. The live smoke test should still record the position spread. **PR #16 review (low):** the prompt's "no letters, no all/none of the above" rule was prompt-only. A code check, `QuestionDefect.OrderDependent`, now enforces it. **Re-check (lighter rule: .NET and tester specialists, two findings escalated to the contrarian and team lead):** E1 (options made of letters, such as "Both A and B") and E2 ("The correct answer is B") were ruled low and fixed. C1, a medium that changes behaviour, was a regression in the fix itself: "first choice" in clinical prose was rejected. It is fixed by dropping `choice` from the ordinal pattern. The patterns are pinned by must-fail and must-pass cases in `QuestionValidatorTests` (403 unit and 93 integration tests pass). Accepted residuals: "D and C" and bare "B and C" options are rejected; "the last/first option" prose is rejected; "Option B+" is rejected; lower-case letter references pass; "Both B and D are correct" passes and is left to the Claude check. The team lead recommended declining another round, and Matt declined it (9 Dec 2026), so the fixed C1 no longer blocks the merge.
- **RC2:** a run cut short by a store error (or a restart) ends Ready with Passed + Rejected < Requested, and the page doesn't say it stopped early. Pair it with the F6 rider in E4.
- **R5:** the SQL-shape test proves `RelatedQuery`, not that `FindRelatedAsync` uses it.
- **Focus loss on `RetryLoadAsync`'s "Try again"** (existed before E3, the same pattern as R2).
- **F2 hunch:** Fluent UI 5.1's `fluent-message-bar` sets `role="status"` itself, so some screen readers may still announce a failure twice. Verify in the E6 accessibility pass.
- **Still open from E2:** the Q2 manual checks (whole-book browser upload, one small PDF with live Voyage) and Q5 (lenient parsing hides damaged pages).

## Review
See `docs/evidence/reviews/2026-12-09-e3-question-generation.md`.
- **Deep review:** 6 first-pass reviewers, then the senior contrarian, then the team lead. 25 findings plus C1–C4. Verdict: **approve with fixes.**
- **Fixed** (commits merged at `0b815ea`):

  | Fix | What changed | Tests |
  |---|---|---|
  | F3 | Canonical `ModelKey` | `EmbeddingOptionsTests` |
  | F6 | `SettleAsync`: Ready if anything passed | `S3_2_4_AC2_Store_failure_keeps_passed`, plus `S3_2_4_AC2_Settle_keeps_passed` on Postgres |
  | F22 / F9 | Mismatch copy in UI, messages and docs | `ZeroExplainsModelMismatch` |
  | C1 | `NoneGenerated` | `S3_2_3_AC3_Nothing_generated_says_so` |
  | F5 | A "yes" naming a problem fails | — |
  | F1, F2, C4 | Polling cap and "Check again"; one announcement channel; help text | — |
  | F12, F13, F20 | Index 2 throughout; Postgres stub with rejections after generation and a shared passage | `S3_2_3_AC3_Rejected_after_generating` |
  | F14, F16, F17, F18, F19, F24 | Test gaps | As listed in the review |
  | F10, F11, F23 | Docs | — |

- **Deferred:** F8, C3 and H1–H5 (see Known limits). **Rejected:** F4, F25.
- **Re-check** of the fix commits (`590aea0..0b815ea`, one round): approve with fixes, no further round. The team lead downgraded R1 and R2 to low.
  - Fixed at `6bd9657`: R1 (the reset warning "deletes all documents and mocks"), R2 and R6 (stopped state announced, focus kept, first-failure logging tested), RC1 (neutral `NonePassed`), and R3 and R4 (this log).
  - Deferred: R5 and RC2.
