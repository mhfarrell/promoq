# Deep review: E2 Study material (9 Dec 2026)

- **Target:** `git diff dev...feat/e2-study-material` at `37448f1`: 60 files, +4,914 / −34
- **Purpose:** Epic E2 Study material. PDF upload with validation; background extraction, chunking and Voyage embedding; the Library and source-passage pages.
- **Verdict (team lead): approve with fixes.** No critical or high findings. The only medium that changes behaviour is C2, a one-line fix. Rated against a local, single-user app: `BACKLOG.md:266` puts a live URL out of scope.
- **Size:** at about 4,900 lines this hit the 6-agent cap on the first pass. Future epics should be split into smaller PRs.

## Reviewers
| Pass | Agent | Model / effort | Scope |
|---|---|---|---|
| 1 | `ui-developer` | opus / medium | Library and Source pages |
| 1 | `dotnet-developer` | opus / medium | `Ai/`, `Data/`, migration, csproj, `Program.cs` |
| 1 | `dotnet-developer` | opus / medium | `Documents/` |
| 1 | `fullstack-developer` | opus / medium | env, compose, docs, end to end |
| 1 | `tester` | opus / medium | unit tests (ran 157/157) |
| 1 | `tester` | opus / medium | integration tests (ran 72/72) |
| 2 | `senior-contrarian` | opus / xhigh | every finding, plus missed ones |
| 3 | `team-lead` | opus / xhigh | final call |

## Threat model, which decided several ratings
The contrarian found the docs disagree. `BACKLOG.md:266` says local Compose only; `README.md:16` and `CLAUDE.md:59` expect a free-tier live URL. The team lead rated everything as local. Items marked **[URL]** become a pre-deploy gate if a public URL ships: F7, F8, F12 and F14 at medium, F13 at high. The main control would then be a config flag that turns uploads off on the public instance, with demo documents loaded in advance.

The team lead checked some facts directly:
- PdfPig 0.1.16's `MaxStackDepth` defaults to 256, so hunch H1 is refuted.
- `RetrievablePassages` has no production caller in E2, so C1 is latent.
- Clean-up of saved batches after a later failure is already tested (`DocumentProcessingTests.cs:121-135`).

## Accepted findings
| # | Sev | Finding | Changes behaviour |
|---|---|---|---|
| C2 | medium | `compose.yaml:11` publishes the app on every interface. E2 adds unauthenticated uploads that spend the Voyage key and pages that show every upload. Bind to `127.0.0.1` | yes |
| F17 | medium | `PassageChunkerTests.cs:65`: the abbreviation test can't fail (998 ≤ 1,000 characters, so the output is the same without the rule) | no |
| F18 / F24 | medium | An embedding timeout (`TaskCanceledException` while the host token is still live) is never tested, so the retry-on-timeout rule has no test | no |
| F23 | medium | Narrowed: the mapping from a page parse failure partway through to `DamagedPage(n)` is untested (saved-batch clean-up is already tested) | no |
| C4 | medium | Verification gap, not a code defect: a full-book upload through the browser and a live Voyage call have never run | no |
| F1 | low | Library: a too-many-files error shows next to the previous batch's "This upload" rows | |
| F2 | low | Source: a superseded load's general catch can overwrite the newer page's state | |
| F4 + C3 | low | Library announcer: identical text is never re-announced, and the batch summary is overwritten by status changes before it renders | |
| F5 + F20 | low | No 320K upper bound on `MaxTokensPerRequest`. Test rows missing for tokens 0 and timeout 0 | |
| F10 | low | README doesn't document `VOYAGE_REQUESTS_PER_MINUTE` or `VOYAGE_TOKENS_PER_MINUTE` | |
| F11 | low | The E2 build log has no token table | |
| F12 (docs) | low [URL] | The build log's "at most 10 × 300 MB" is wrong: 10 is per batch, and the queue is unbounded | |
| F13 (comment) | low [URL] | `PdfTextReader.cs:22` claims the per-page cut bounds memory; it bounds only the stored text | |
| F21 | low | The file-release test can't fail on the ubuntu CI runner | |
| F22 | low | Untested branches: `MaxCharsPerPage` cut, empty-text `ArgumentException`, 500/502/504 retries, Source "Try again" | |
| F25 | low | `HealthWhenDatabaseDownTests` startup recovery deletes files in the real temp upload folder | |
| C6 (docs) | low | Record the reading of the AC: the page limit is checked at open, before extraction, which meets "before full processing" | |

## Fix list (team lead's order)
1. **fullstack**: C2. Change the compose port binding to loopback and add a README line.
2. **tester**: F23. Add a PDF with a broken page N, plus a processor test (Failed, `DamagedPage(N)`, no passages, no temp files).
3. **tester**: F18/F24. Let `ScriptedEmbedder` take the exception to throw. Add two timeout tests: one ends Ready with 3 calls; one ends `EmbeddingFailed` with no passages.
4. **tester**: F17. Use input that the abbreviation rule actually changes.
5. **ui**: F1, F4, C3 and F2, plus tests (including the Source retry test).
6. **dotnet**: F5/F20. Add the validator upper bound and the test rows.
7. **dotnet**: correct the comments for F13 (`PdfTextReader.cs:22`) and C1 (`PassageQueries.cs`: retrieval must also match the active embedding provider; E3 prerequisite).
8. **tester**: F21, F22 (bullets 2–3) and F25.
9. **fullstack (docs)**: F10 README; F11 token table; build log "Known limits" covering F12, F13, F7/F8, F14, F15, F16, C5, C6, C1, C4, and the deferred follow-ups F3, F6, F9, F19.

After the fixes: one re-check, a `deep-review` limited to the fix commits. The PR description names the mediums that don't change behaviour (F17, F18/F24, F23, C4).

## Deferred and rejected (team lead's reasons)
| # | Call | Reason |
|---|---|---|
| F3 | defer | Real accessibility gap (focus after retry, Source status region), but a behaviour change across two pages. Do it as its own accessibility follow-up |
| F6 | defer | Retries skip the pacer, but no second pacer caller exists yet. Revisit if query embedding arrives (H2, H5) |
| F7 | defer [URL] | The k8s skeleton isn't in the diff and is out of scope. One process is already recorded. Conditional status writes wait for a hosting decision |
| F8 | defer [URL] | Same skeleton. The ~1.2 GB peak is recorded as a hosting constraint |
| F9 | defer | Nothing sets `Documents__*` outside the tests, and the contrarian disproved the second scenario. Wire it into Library only when a host needs lower limits |
| F14 | defer [URL] | Local only, and the numbers were wrong: a 30M cap would reject the reference textbook |
| F15 | defer | S2.2.2 requires the batch-level retry. The double spend is limited to one batch; accepted |
| F16 | defer | The proposed fix retries into the same database outage. Known limit: the document stays Processing until restart |
| F19 | defer | Real-clock polling tests. Injecting `TimeProvider` changes behaviour; follow-up |
| C1 | defer (low) | Downgraded from medium: no production reader of `RetrievablePassages` in E2. Comment fixed now; an E3 prerequisite (Q3) |
| C5 | defer | No acceptance criterion requires duplicate detection. Record the re-upload cost; S6.1.1 must not count two copies of one file as "both documents" |
| H1–H5 | not promoted | H1 refuted (default 256). H2 and H5 go with F6. H3 unverified. H4 depends on Q1 |

## Contrarian disputes that changed the outcome
- **Threat model:** rating against a local app moved F7, F8, F12, F13 and F14 from medium to low or deferred.
- **F13 mechanism:** a managed out-of-memory error is already caught. Only the host killing the process for memory, or a stack overflow, would bring it down, so the fix is the comment.
- **F14 numbers:** Gray's is about 730 characters per page, not 3–4k. The proposed cap would have rejected the textbook D10 exists for.
- **Duplicates:** F5 with F20, F18 with F24, and F22's first bullet with F23.
- **F23 narrowed:** saved-batch clean-up is already tested.
- **New findings:** C2 (loopback) and C3 (announcer) were accepted. C1 (vector provenance) was downgraded.

## Questions for Matt
- **Q1:** is there a live URL before the assessment? This sets the threat model, and the docs need aligning either way.
- **Q2:** do the manual checks (whole-book browser upload, live Voyage) block the merge into `dev`? The team lead recommends no, but run both before E3.
- **Q3:** add to S3.1.1 that passages embedded by a different provider or model are never returned?
- **Q4:** is loopback-only Compose OK, given there would be no LAN or phone demo?


## Re-check (fix commits 8ebec98..e79924d)
- **Reviewers:** `ui-developer`, `dotnet-developer`, `fullstack-developer` and `tester` (opus medium, first pass); `senior-contrarian` and `team-lead` (opus xhigh).
- **Verdict: approve with fixes.** No critical or high findings; no further round needed. The team lead downgraded R1 and R5 to low.

| ID | Decision | Severity | Note |
|---|---|---|---|
| R1 | accept | low | Wording only: the 320K bound is voyage-4's. A model-aware cap is deferred |
| R2 | accept | low | Voyage pacing variables added to the BACKLOG Config table |
| R3 | accept | low | Log cites the BACKLOG "Out of scope" section, not a line number |
| R4 | accept | low | PROMOQ.md "Open decisions" marked superseded |
| R5 | accept | low | Explicit `aria-atomic="true"` on the announcer |
| R6 | accept | low | Cleanup assertion folded into the existing Fact |
| RC1 | accept | medium, Changes behaviour: no | Open deviation from S2.1.2 AC3, logged; Q5 |
| RC2 | defer | medium, Changes behaviour: no | E3 prerequisite; Q6 |
| RC3 | defer | low | Pre-existing; goes with F3 |
| F21 hunch | note | | Merge only once the ubuntu CI test job passes |

## Questions for Matt (re-check)
- **Q5:** S2.1.2 AC3: accept that pages with damaged compressed content read as empty (and a PDF corrupt throughout fails with the scanned-PDF/OCR reason), or report "n pages unreadable"?
- **Q6:** after a provider or model switch, existing documents show Ready but feed nothing to E3 and can't be deleted. Settle before E3: reset with `docker compose down -v`, or re-embed from the stored passage text?
