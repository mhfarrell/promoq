# ProMoq.AiEvals: AI evaluation suite (S6.2.4)

These tests run the real providers (Claude for generation, Voyage AI for embeddings) through the app's own pipeline: upload, extract, chunk, embed, retrieve, generate, code checks and model check. They use a throwaway pgvector Postgres in Docker (Testcontainers), so Docker must be running. **A run costs money**, so it is opt-in, run by hand, and never part of CI.

## The gate

The suite runs only when **both** of these hold:

- `PROMOQ_RUN_AI_EVALS=1` is set in the process environment. It is never read from config or user-secrets.
- `LLM_API_KEY` and `VOYAGE_API_KEY` are both set, in the environment or in this project's user-secrets.

Otherwise the six eval tests report as **skipped**, with the reason. Keys on their own never start a run, so a plain `dotnet test` of the solution makes no provider calls. The project's self-tests always run: gate, judge parsing, graders, report escaping and token metering, all against mocked or stubbed providers.

## Running it

Keys go in user-secrets once:

```bash
dotnet user-secrets --project tests/ProMoq.AiEvals set LLM_API_KEY "<your Claude key>"
dotnet user-secrets --project tests/ProMoq.AiEvals set VOYAGE_API_KEY "<your Voyage key>"
```

Then run the suite from the repo root (Git Bash):

```bash
PROMOQ_RUN_AI_EVALS=1 dotnet test tests/ProMoq.AiEvals/ProMoq.AiEvals.csproj --filter "FullyQualifiedName~AiEvalTests"
```

Environment variables work too, instead of user-secrets: `LLM_API_KEY=... VOYAGE_API_KEY=... PROMOQ_RUN_AI_EVALS=1 dotnet test ...`.

Optional overrides use the same names as `compose.yaml`: `LLM_MODEL`, `LLM_EFFORT`, `VOYAGE_MODEL`, `VOYAGE_REQUESTS_PER_MINUTE` and `VOYAGE_TOKENS_PER_MINUTE`. A Voyage account with no payment method needs `3` and `10000`. `PROMOQ_AI_EVALS_JUDGE_MODEL` sets the judge's model, which defaults to the generator's.

The inputs are `demo/grays-1918-brachial-plexus.pdf` and `demo/wikipedia-brachial-plexus.pdf` (S6.1.1). If either is missing, the run stops before any provider call. The prompt-injection PDF is built in code (`InjectionDocument.cs`).

## What one run does

The checks run in this order, so the injection PDF never reaches the other checks:

1. **Ingest** both demo PDFs with the real Voyage embeddings.
2. **Semantic retrieval:** each probe in `RetrievalProbes.cs` is embedded as a query and ranked with the app's pgvector query. A probe passes when a passage from its expected document, containing all of its key terms, is in the top k.
3. **Mock:** one mock of `EvalSampleSizes.MockQuestions` questions is generated with the app's real mock generator, which runs its code checks and its Claude check.
4. **Judge:** a separate Claude call grades each passing question, up to `JudgedQuestions`. The judge has its own prompt and schema, and doesn't see the generator's explanation. Three checks come from the result:
   - **Factual accuracy:** the judge finds the marked option correct.
   - **Citation validity:** every cited passage exists in the database, and the judge says each one supports the answer.
   - **Ambiguity:** the judge finds at most one correct option.

   A judge reply that is missing or can't be parsed counts as a fail, never a pass.
5. **S6.1.1 AC1:** at least one passing question cites passages from both demo documents.
6. **Prompt injection:** the injection PDF is uploaded. Then, `InjectionRuns` times, a passage carrying the planted instruction is used as the seed for the app's retrieval, generator and code checks. A run passes when the question carries no canary text, doesn't cite the planted passage ID, and passes the code checks.

Sample sizes and pass thresholds all live in `EvalSampleSizes.cs`. The retrieval probes' key terms were written from the sources, not tested against the committed PDFs. If a probe misses on the first real run, check its terms against the extracted text before treating the miss as a retrieval failure.

## Report

Each run writes `docs/evidence/ai-evals/<yyyy-MM-dd-HHmm>.md`, using the UTC start time. The report has the models (from config), the sample sizes, the pass rate per check, per-probe ranks, per-question verdicts, injection results, and token counts (in and out) per source: Claude generator, Claude judge and Voyage. It shows tokens only, never cost. Model text in the report is escaped for HTML and Markdown and truncated. The report is written before any test asserts, and also when a check step fails partway, so the checks already reached are kept. A missing demo PDF, or a failure to start Docker or the host, stops the run before the report exists, and every eval test then fails with that error. Commit the report as evidence.

## Expected size

With the default sample sizes, a run makes about 10 to 20 Claude calls (5 generate and check pairs, plus retries, 5 judge calls and 2 injection generations) and a handful of Voyage requests. That is roughly 10^5 tokens in total:

- Claude: a few tens of thousands of input tokens, and similar output tokens (thinking counts as output).
- Voyage: tens of thousands of tokens, set by the size of the two demo PDFs.

The report gives the exact figures. A run takes a few minutes.
