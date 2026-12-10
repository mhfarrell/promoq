# Deep review: PR #27, wait out Voyage rate limits (S2.2.4)

- **Target:** `git diff origin/dev...origin/fix/voyage-rate-limits` (head `0a7f95e` plus the merge of dev)
- **Size:** 15 files, 1,165 lines added and 149 deleted
  - .NET: 518
  - tests: 645
  - docs and config: 15

## Reviewers

| Pass | Agent | Model / effort | Count | Scope |
|---|---|---|---|---|
| 1 | dotnet-developer | opus, agent default | 2 | `VoyageEmbeddingProvider.cs`; pacer, options, validator and processor |
| 1 | fullstack-developer | opus, agent default | 1 | config and docs, end to end |
| 1 | tester | opus, agent default | 1 | the whole change against its tests |
| 2 | senior-contrarian | opus xhigh | 1 | F1–F11, plus misses |
| 3 | team-lead | opus xhigh | 1 | final rulings |

## First-pass findings, in brief
The full text is in the reviewers' findings files. Each finding is cited by number below.

| # | Reviewer | Severity | Finding |
|---|---|---|---|
| F1 | dotnet1 | medium | The query 60 s budget bounds only the 429 streak, not the caller's wait |
| F2 | dotnet1 | low | `Retry-After: 0` with a stated limit at or above the current one gives no wait and no slowdown |
| F3 | dotnet1 | low | The error body is read in full before it's cut, on every 429 |
| F4 | dotnet2 | medium (changes behaviour) | Stated limits stay as the ceiling after the user adds a payment method |
| F5 | fullstack | medium | The NoPaymentMethod text omits that a restart is needed |
| F6 | fullstack | low | Two S2.2.4 ACs merged onto one line |
| F7 | fullstack | low | The query AC cites mock generation, but nothing embeds queries |
| F8 | tester | medium | The backoff overflow guard has no test |
| F9 | tester | medium | Key redaction of the 429 detail is untested |
| F10 | tester | low | Clamping the last wait to the end of the window is untested |
| F11 | tester | low | Same as F6 |

## Contrarian disputes that changed the outcome
- **C1 [medium, changes behaviour]:** an account without a payment method never sees `NoPaymentMethod`.
  - The stated 3/10K limits become the ceiling, so requests succeed and the 429 streak resets.
  - A large upload therefore crawls silently for hours and blocks the single document queue, and a restart discards its progress.
  - This reframed F4 and F5.
- **F1 and F7:** delete the query path; no caller exists (`PassageRetriever.cs:65`).
- **F3:** overstated. The buffer is capped at 64 MB and already fully read by `SendAsync`.
- **F10:** the proposed delay sequence was wrong. Test the exact give-up time instead.
- **C2 [low]:** a failure or restart discards hours of embedding (no resume).
- **C3 [low]:** the token estimate is about 1.7 times Voyage's count.

## Team lead's output (verbatim)

**Verdict: approve with fixes.** The temporary-429 handling is sound and stays: `Retry-After`, backoff, the halving pacer with recovery, the rate-limit window, redaction and the deterministic clocks. One design call is needed before merge.

As built, an account without a payment method never gets the `NoPaymentMethod` message. The 429 lowers the pacer's ceiling to 3/10K, the requests then succeed, and each success resets the window, so a large upload just crawls with no reason shown. I checked this against the code: the ceiling drops at `VoyageRequestPacer.cs:137-147` and the streak resets at `VoyageEmbeddingProvider.cs:125`.

### Rulings

All severities below are final.

- **C1 [medium, changes behaviour]: accept. My decision is to fail fast.** When a 429 mentions "payment method" and the configured pacing is above the limits Voyage states, throw at once and leave the pacer untouched. The PR as written swaps a fast, misleading failure for many silent hours, a blocked queue and progress lost on restart. Failing fast gives an actionable reason at once, and a slow run stays available as a choice the user makes by setting the README's 3/10000 pacing.
- **F4 [medium, changes behaviour]: accept, closed by the C1 fix.** A payment-method 429 no longer reaches `SlowDown`, so its stated limits never become the ceiling. Other 429 texts that state figures still set a ceiling that lasts until restart. I'm deferring that as a follow-up: no scenario for it is confirmed, and doubling back every minute against a real limit would cause a 429 every couple of minutes.
- **F5 [medium, changes behaviour]: accept the problem, reject its fix.** Under fail-fast, "add a payment method, then upload again" becomes true with no restart, so "restart ProMoq" would be wrong. F4, F5 and C1 are one behaviour-changing medium, which settles the conflicting labels.
- **F1 [low]: accept, using the contrarian's fix.** Delete the query path rather than add a deadline. Nothing embeds a query: `PassageRetriever.cs:65` records the decision to rank by the stored vector. A future query caller can bound its own wait with its `CancellationToken`.
- **F7 [low]: accept.** Delete AC5. "For example in mock generation" is false.
- **F2 [low]: accept the delay floor only.** On a 429, wait `max(Retry-After, the backoff for that streak count)`, still capped by `MaxRetryDelay` and by the time left in the window. This stops the hammering. The contrarian's broader point (stated limits at or above the current ones don't slow the pacer) needs no pacer change: there is one document reader, so the backoff floor is enough.
- **F3: reject.** The client caps the buffer at 64 MB (`AiServiceCollectionExtensions.cs:91`), and `SendAsync` already buffers the whole body, so a streamed read saves nothing. The F2 floor also limits how often a 429 body is read.
- **F6 and F11 [low]: accept, one fix.** Restore the line break at `BACKLOG.md:132`.
- **F8 [low]: accept.** Add `[InlineData(60)]` to `S2_2_4_AC2_Gives_up_after_wait`.
- **F9 [low]: accept.** The existing `NotContain(_apiKey)` assertions can't fail, because their response bodies never hold the key. Add a test that can.
- **F10 [low]: accept the gap, using the contrarian's correction.** Neither hand trace was run, and F2 changes the timings. The acceptance test is: removing the clamp at `VoyageEmbeddingProvider.cs:266-269` must make a test fail. A fixed delay sequence is not the test.
- **C2 [low]: defer.** Add a BACKLOG follow-up: failure or restart discards an embedding run's passages, and resume is its own story. Fail-fast removes most of the exposure.
- **C3: reject.** The conservative token estimate is deliberate (comment at `:63`), and after fail-fast the slow path is something the user chooses.
- **Hunches:**
  - "First RPM figure pinned until restart" goes in the follow-up deferred under F4.
  - The 60 s cap on `Retry-After` and the cut-off over 8,192 characters: no action.

### Fix list, in order

1. **C1 fail-fast, in `WaitOutRateLimitAsync`.**
   - **Where the check goes:** after the detail is read, but before `streak.Record` and before `_pacer.SlowDown` at line 253.
   - **When it throws:** the detail contains "payment method" (case-insensitive), and the configured RPM is above the stated RPM, or the configured TPM is above the stated TPM. Either one is enough.
   - **What it compares:** the configured `_options` values (with the pacer's minimum of 1), never the pacer's current limits. If no figure parses, compare with `LowestRequestsPerMinute` / `LowestTokensPerMinute`.
   - **What it throws:** `EmbeddingRateLimitedException(noPaymentMethod: true, …)`, with Voyage's excerpt in the exception and the log only.
   - **Unchanged:** if the configured pacing is at or below the stated limits, the existing wait path applies.
2. **Text that fail-fast makes false.** Update each of these:
   - the `EmbeddingRateLimitedException` XML doc and its message ("whole window", "N times over X min")
   - the provider class doc
   - log 2020 in `DocumentProcessor` ("for the whole wait")
   - the README sentence "fails only when 429s go on for…"
   - `.env.example`: drop the "(such as 3 RPM and 10K TPM)" example from the "hold until restart" line
   - `DocumentMessages.NoPaymentMethod`: keep "add one at dashboard.voyageai.com", and add "or lower the Voyage pacing as the README describes", then "upload it again"
   - BACKLOG AC1: drop the 3/10K example
   - BACKLOG AC3: given a no-payment-method 429 with configured pacing above the stated limits, the document fails at once with `NoPaymentMethod`, the pacing is unchanged, and Voyage's text goes to the logs only
   - the PR description's purpose line
3. **Tests for C1.**
   - Unit, default pacing plus a payment-method 429: it throws at once, only one request is sent, there's no delay, and the pacer's `RequestsPerMinute` / `TokensPerMinute` still equal the configured values.
   - Unit, configured 3/10000 plus the same 429: it waits and then succeeds.
   - Integration: re-map `S2_2_4_AC3_No_payment_fails` (currently tagged "AC2 AC3") to AC3 as a fail-fast case.
   - Integration: keep at least one AC2 window-expiry test whose 429 body has no "payment method".
4. **Remove the query path (F1, F7).**
   - `QueryRateLimitWait`
   - the ternary at `:109`
   - the `cref` to it in `EmbeddingOptions.cs`, which would otherwise dangle
   - the mention in the provider class doc
   - BACKLOG AC5
   - `S2_2_4_AC5_Query_wait_is_short`
5. **F2 floor.** Use `max(requested, backoff(streak.Count))` for 429 waits only. Test it with a run of `Retry-After: 0` answers: the waits must grow (2, 4, 8 s…).
6. **F6/F11:** the BACKLOG line break. Do it together with the AC edits in step 2.
7. **F8:** `[InlineData(60)]`.
8. **F9:** a test that answers 429 with a `detail` holding the key, once plain and once with one character `\u`-escaped, followed by a success. Assert the logs and the exception don't contain the key and do contain `[redacted]`.
9. **F10:** an exact give-up-time assertion in a case where the clamp fires. Prove it by removing the clamp and seeing the test fail.
10. **BACKLOG follow-ups:**
    - C2: no resume, so a failure or restart discards an embedding run's passages
    - the F4 residual: stated limits from other 429 texts hold until restart

### Process

- These fixes should be well under 600 lines. That means one re-check, done by fresh `dotnet-developer`, `tester` and `fullstack-developer` reviewers (the last for README, `.env.example` and BACKLOG), in parallel, covering the fix commits only.
- C1, F4 and F5 together are a medium that changes behaviour. After the fix and its re-check, ask Matt whether to run another round, and name it in the PR description.

**For Matt (the trade-off, his to overturn):** on an account with no payment method and default pacing, any upload that triggers a 429 now fails at once with a reason the user can act on. The PR as written would finish small and medium uploads slowly, without the user having to change anything, but it crawls silently for hours on a large one. The 33-passage Gray's run in HANDOFF never hit a 429, so it isn't affected. If Matt prefers the crawl, the fix becomes F4's "better option" instead: stated ceilings that expire after a long quiet period, plus README text on the rate and the blocked queue.

## Outcome
- **Matt chose fail-fast** (10 Dec 2026). The fix list was applied in `119b936..90329ab` (unit tests: 610 passed; `RateLimitTests`: 5 passed).
- **One re-check** of the fix commits, by fresh opus agents (dotnet-developer, tester and fullstack-developer):
  - all three approved
  - four lows, all fixed with tests in `32cea77`, with no further round (review-cycle cap):
    - the window-expiry route now says `NoPaymentMethodSlow`, without the advice to lower the pacing (a `FailedFast` flag on the exception)
    - BACKLOG AC2 covers that route
    - a test for the window running out on payment-method 429s
    - tests for the fallback to the lowest published limits
- **Final runs:**
  - unit tests: 613 passed
  - integration tests: 126 of 127 passed
  - the one failure (`AppShellTests` nav focus style) was already on dev since PR #24, and is fixed separately in PR #28
- **Medium that changes behaviour (C1/F4/F5):** fixed, and its re-check found nothing critical, high or behaviour-changing, so no extra round was needed.
