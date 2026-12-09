# E2 build log: Study material (9 Dec 2026)

Branch `feat/e2-study-material`, from `dev` at `4270c4f`.

## Decisions
| When | Decision | Why |
|---|---|---|
| Start | **Limits raised to 300 MB / 5,000 pages** (backlog D10, S2.1.2 updated). Matt chose it from three options | Matt's two reference PDFs are whole textbooks: Gray's Anatomy 1918 (13 MB, 4,324 pages) and a 276 MB, 4,273-page medical textbook. Both broke the original 20 MB / 300-page limit |
| Start | The copyrighted textbook is **for local manual testing only**. It's never committed, and never appears in fixtures, screenshots or evidence beyond its size and page count | The repo rule: demo content must be licensed for LLM use. Gray's 1918 is public domain |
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
| Unit tests (`dotnet test tests/ProMoq.UnitTests`) | 157/157 pass |
| Integration tests (`dotnet test tests/ProMoq.IntegrationTests`, Testcontainers Postgres, Tailwind built) | 72/72 pass |
| Backend manual run, Gray's (Fake embeddings) | 4,324 pages, *Ready* in 11.3 s, 6,814 passages, 394 MB peak, temp file removed |
| Backend manual run, private textbook (numbers only) | 4,273 pages, *Ready* in 41.4 s, 37,085 passages, about 1.2 GB peak (one vector-heavy page inside PdfPig) |
| `docker compose up --build` (`WEB_PORT=8090`; 8080 was taken by another local container), Chrome | Uploaded a 1,200-page Gray's excerpt (3 MB) and a fake `.pdf` in one batch. The excerpt went to *Ready* with 2,115 passages, all embedded; the fake was rejected with "PDF files only" and the excerpt still went through. `/sources/324` shows the document, page and highlighted passage; `/sources/abc` shows "Source removed or not found" |
| Upload of the full 13 MB / 276 MB books through the browser | **Not run.** The browser automation tool caps uploads at 10 MB, so the excerpt was used. The whole-book pipeline is covered by the backend runs above; the large-file browser path needs Matt to check by hand |

## Known limits, accepted or carried forward
- One process only: the queue is in memory, and startup recovery assumes no other replica is running.
- No per-page memory or time guard inside PdfPig (a hostile page can be expensive), and no total disk cap for queued uploads (at most 10 × 300 MB).
