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
