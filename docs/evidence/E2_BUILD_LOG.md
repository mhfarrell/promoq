# E2 build log: Study material (9 Dec 2026)

Branch `feat/e2-study-material`, from `dev` at `4270c4f`.

## Decisions
| When | Decision | Why |
|---|---|---|
| Start | **Limits raised to 300 MB / 5,000 pages** (backlog D10, S2.1.2 updated). Matt chose it from three options | Matt's two reference PDFs are whole textbooks: Gray's Anatomy 1918 (13 MB, 4,324 pages) and a 276 MB, 4,273-page medical textbook. Both broke the original 20 MB / 300-page limit |
| Start | The copyrighted textbook is **for local manual testing only**. It's never committed, and never appears in fixtures, screenshots or evidence beyond its size and page count | The repo rule: demo content must be licensed for LLM use. Gray's 1918 is public domain |
| 9 Dec, review | **Q1: local only.** No live URL before the assessment. `CLAUDE.md`, `README.md` and `BACKLOG.md` "Out of scope" now agree: local Compose only, live URL out of scope | Sets the threat model: a local app, so the hosting findings (F7, F8, F14) are deferred |
| 9 Dec, review | **Q2: manual checks don't block the merge.** The whole-book browser upload (Gray's and the 276 MB book) and one small PDF with live Voyage run before E3 | The pipeline is covered by the backend runs and mocked-handler tests; see C4 below |
| 9 Dec, review | **Q3: S3.1.1 gets an AC.** Passages embedded by a different provider or model than the active one are never returned | Review finding C1: vectors from different models aren't comparable |
| 9 Dec, review | **Q4: Compose binds to loopback** (`127.0.0.1:${WEB_PORT:-8080}:8080`) | Review finding C2: no accounts, so anyone on the network could upload |
| Start | **PdfPig 0.1.16** for text extraction | Spike below: it opens both books by streaming, and its memory use stays bounded |

## Spike: PdfPig on the reference books (before any contract)
| Book | Pages | Open | First 400 pages | Peak memory | Text |
|---|---|---|---|---|---|
| Gray's Anatomy 1918 (OCR'd scan) | 4,324 | 1.4 s | 3.3 s, about 730 characters per page | 113 MB | Text layer on every page; OCR noise and double spaces |
| Medical textbook | 4,273 | 0.3 s | 5.9 s, about 6,900 characters per page | 410 MB | Clean, dense text; some words run together |

What it means for the design:
- Processing must work in page batches, one document at a time. The textbook alone is about 30k passages and about 7.5M embedding tokens.
- Text is cleaned before it's stored: NUL characters are stripped and whitespace collapsed.

## Plan and orchestration
- The main session (opus) ran the orientation, the spike and an advisor check, then wrote the contracts commit (`Documents/IDocumentLibrary.cs`). The commit holds only the interface and DTOs; the entity changes and the migration belong to the backend agent.
- Two agents work in parallel, each in its own worktree with separate file ownership:
  - `dotnet-developer` (opus xhigh: background processing, data integrity, the untrusted-upload boundary). Owns validation, extraction, chunking, the Voyage client, the background queue, the migration and the services.
  - `ui-developer` (opus medium). Owns the Library upload UI and the `/sources/{passageId}` page, and tests against a mock of the interface.
- Afterwards: merge both, run the full suite once, run Gray's end to end under `docker compose up` with the Fake providers, then a fresh deep-review.

## What happened
- **The worktree base was wrong.** The Agent tool's automatic worktree (`isolation: worktree`) was based on an old commit (`07c2549`), not the contracts commit. Both agents caught it at their pre-flight HEAD check and stopped before editing. The fix: create the worktrees by hand (`git worktree add -b feat/e2-<area> .claude/worktrees/e2-<area> 686125d`) and pin each agent to its path. A lesson for `/learn`: always give an agent a pre-flight HEAD check, and create worktrees explicitly when the base isn't the default branch.
- **UI** (`feat/e2-ui`, 4 commits): Library upload (multi-file, the size limit checked before streaming, a failure in one file doesn't stop the others, live status and page progress, polling only while something is processing, aria-live) and `/sources/{id}` (passage highlighted, neighbours, friendly not-found). Deviation: the route takes a string ID and parses it, so a non-numeric ID also gets the friendly message.
- **Backend** (`feat/e2-backend`, 9 commits): `%PDF-` check, size counted while streaming, PdfPig extraction in 50-page batches (the PDF is reopened every 500 pages to cap its cache), cleaner, deterministic chunker, in-memory queue with one worker, recovery at startup, Voyage client with pacing and 429 backoff, delete-all-passages when embedding fails, one migration (`AddDocumentProcessing`), and a DbContext factory so a circuit's overlapping calls are safe.
- **Voyage limits** from the official docs: 1,000 texts and 320K tokens per request for voyage-4; tier 1 allows 2,000 RPM and 8M TPM. The client was tested against a mocked handler only, never live.
- **Merge:** both branches merged into `feat/e2-study-material` with no conflicts.

## Verification
| Check | Result |
|---|---|
| Unit tests (`dotnet test tests/ProMoq.UnitTests`) | 157/157 pass; 175/175 after the review fixes |
| Integration tests (`dotnet test tests/ProMoq.IntegrationTests`, Testcontainers Postgres, Tailwind built) | 72/72 pass; 76/76 after the review fixes |
| Backend manual run, Gray's (Fake embeddings) | 4,324 pages, *Ready* in 11.3 s, 6,814 passages, 394 MB peak, temp file removed |
| Backend manual run, private textbook (numbers only) | 4,273 pages, *Ready* in 41.4 s, 37,085 passages, about 1.2 GB peak (one vector-heavy page inside PdfPig) |
| `docker compose up --build` (`WEB_PORT=8090`; 8080 was taken by another local container), Chrome | Uploaded a 1,200-page Gray's excerpt (3 MB) and a fake `.pdf` in one batch. The excerpt went to *Ready* with 2,115 passages, all embedded; the fake was rejected with "PDF files only" and the excerpt still went through. `/sources/324` shows the document, page and highlighted passage; `/sources/abc` shows "Source removed or not found" |
| Upload of the full 13 MB / 276 MB books through the browser | **Not run.** The browser automation tool caps uploads at 10 MB, so the excerpt was used. The whole-book pipeline is covered by the backend runs above; the large-file browser path needs Matt to check by hand |

## Known limits, accepted or carried forward
- **One process only (F7).** The queue is in memory, and startup recovery assumes no other replica is running. The Kubernetes skeleton is never deployed, so its rolling update overlap is not addressed. Conditional status writes wait for a hosting decision.
- **Uploads waiting on disk are unbounded (F12).** The 10-file limit applies per selection, not in total, and the queue is unbounded, so repeated batches of up to 300 MB files each fill the temp directory. This corrects the earlier "at most 10 x 300 MB". Accepted while the app is local and bound to loopback.
- **The per-page cut limits stored text, not parse memory (F13).** `MaxCharsPerPage` applies after PdfPig has built the page text. A managed out-of-memory error is caught and fails the document; only the host killing the process for memory, or a stack overflow, takes the app down. PdfPig 0.1.16 offers `ParsingOptions.FilterProvider` and `MaxStackDepth` for a real fix; deferred.
- **Memory peak of about 1.2 GB (F7/F8).** Measured on the 276 MB textbook (one vector-heavy page inside PdfPig). A host for the 300 MB / 5,000-page limits needs about 1.5 GB of RAM; otherwise lower `Documents__MaxUploadBytes` and `Documents__MaxPages`. `compose.yaml` sets no memory limit.
- **No per-document text budget (F14).** A crafted 5,000-page PDF could send about 500M characters to Voyage. The textbook is about 29.5M characters and Gray's about 3M, so a cap must be 40M or more, or a per-page average. A per-document cap doesn't limit total spend anyway. Deferred while local.
- **The batch retry can pay twice (F15).** S2.2.2 requires the batch-level retry, so if one request of a 50-page batch fails after its own retries, the whole batch is re-sent, including requests that already succeeded. Limited to one batch; accepted.
- **A database outage can leave a document stuck (F16).** If Postgres is down when `FailAsync` runs, the row stays Processing until the next restart and open Library tabs keep polling. Retrying into the same outage doesn't help; accepted.
- **Duplicate uploads aren't detected (C5).** No acceptance criterion requires it. Re-uploading the textbook after a failure costs another ~7.5M tokens, and the same file twice leaves twin vectors, so S6.1.1 must not count two copies of one file as "both documents".
- **The page limit is checked at open (C6).** A PDF over 5,000 pages is accepted ("Uploaded"), waits behind the worker, then fails before extraction starts. Reading: S2.1.2 AC2 "rejected before full processing" is met, since the check happens when the file is opened and before any text is extracted or embedded. Checking at upload would cost 0.3 to 1.4 s per file.
- **Retrieval must match the embedding model (C1).** `RetrievablePassages` filters on Ready documents only, and passages don't record which provider or model embedded them. Nothing reads it in E2. An E3 prerequisite, now an AC on S3.1.1 (Q3). Re-check: after a provider or model switch, documents still show Ready but feed nothing to E3 and can't be deleted. The user-visible outcome must be settled before E3 (Q6: reset with `docker compose down -v`, or re-embed from the stored passage text).
- **Open deviation from S2.1.2 AC3, pending Matt (Q5: accept, or report "n pages unreadable").** `PdfTextReader` opens files with `UseLenientParsing = true`. With that, PdfPig 0.1.16 doesn't throw on a page whose compressed content is garbage (Flate or ASCII85): the page reads as empty text, so it is dropped without a message and `DamagedPage(n)` fires only for rarer faults, such as bad hex encoding. AC3 says a corrupt PDF is marked Failed with a plain reason, so a document with damaged pages in the middle goes Ready with no passages from them. A PDF corrupt throughout fails with the scanned-PDF/OCR reason, which is the wrong reason. Not a deferral: it waits for Matt's decision.
- **Whole-book path never run in a browser (C4, open item).** The 13 MB and 276 MB browser uploads (the automation tool caps at 10 MB) and a live Voyage call have not run: request shape, throughput and a 276 MB stream over a Blazor Server connection are unverified. Per Q2 they don't block the merge. **Open item for Matt, before E3:** one whole-book upload under Compose with Fake embeddings (Gray's, then the 276 MB book), and one small PDF with live Voyage embeddings; log both here.

## Deferred follow-ups (from the review)
- **F3:** accessibility: focus after retry and a status region on the Source page; a behaviour change across two pages, so its own follow-up.
- **F6:** retries skip the rate pacer. Revisit if query embedding arrives (E3).
- **F9:** wire `Documents__*` limits into the Library page only when a host needs lower limits; nothing sets them outside tests today.
- **F19:** polling tests use the real clock. Inject `TimeProvider` as a follow-up.
- **R1 (re-check):** make the token cap model-aware. The 120K for voyage-4-large comes from a repo comment and is unverified against Voyage's docs.
- **RC3 (re-check):** a repeated too-many-files alert isn't re-announced (pre-existing). Goes with F3.

## Tokens
Tokens only, from Claude Code's subagent totals.

| Phase | Agent | Model / effort | Tokens |
|---|---|---|---|
| Build (aborted launch, wrong worktree base) | dotnet-developer + ui-developer | opus xhigh / opus medium | 49.0k + 48.0k |
| Build | dotnet-developer (backend) | opus xhigh | 350.7k |
| Build | ui-developer (UI) | opus medium | 102.2k |
| Review pass 1 | ui-developer | opus medium | 63.5k |
| Review pass 1 | dotnet-developer (Ai/Data) | opus medium | 83.6k |
| Review pass 1 | dotnet-developer (Documents) | opus medium | 96.7k |
| Review pass 1 | fullstack-developer | opus medium | 100.6k |
| Review pass 1 | tester (unit) | opus medium | 147.0k |
| Review pass 1 | tester (integration) | opus medium | 118.6k |
| Review pass 2 | senior-contrarian | opus xhigh | 177.8k |
| Review pass 3 | team-lead | opus xhigh | 121.2k |
| Fixes | tester (test gaps) | opus medium | 118.7k |
| Fixes | ui-developer (announcer, stale rows, Source) | opus medium | 97.7k |
| Fixes | fullstack-developer (validator, comments, docs) | sonnet | 77.4k |
| Re-check pass 1 | ui-developer | opus medium | 69.3k |
| Re-check pass 1 | dotnet-developer | opus medium | 58.4k |
| Re-check pass 1 | fullstack-developer | opus medium | 63.5k |
| Re-check pass 1 | tester | opus medium | 96.5k |
| Re-check pass 2 | senior-contrarian | opus xhigh | 124.0k |
| Re-check pass 3 | team-lead | opus xhigh | (see note) |

Subagent totals as reported by Claude Code. The main session's `/cost` figures (and the team-lead re-check figure) are added by Matt at the end.

## Merge
- **The merge condition couldn't be met as written.** The team lead required the ubuntu CI test job to pass, but CI (`ci.yml`) has no .NET build or test job: it runs only `secret-scan` and `hook-tests` (plus `deploy-config`). The condition existed to prove the file-release test (F21) on Linux, so it was met directly: the unit suite was run in `mcr.microsoft.com/dotnet/sdk:10.0` on a clean `git archive` of the branch, and 175/175 passed. The fix-round tester had already shown, in a Linux container, that the test fails when the handle leaks.
- **Out-of-scope finding:** CLAUDE.md lists "build, test" for CI, but no workflow runs `dotnet build` or `dotnet test`. Add a .NET build and test job (with Testcontainers for integration) as a follow-up, probably in E6.
