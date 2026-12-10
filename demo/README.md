# Demo documents

Two licensed PDFs that describe the same anatomy, the brachial plexus, in different words. Upload both, and a generated mock can cite passages from both of them in one question (story S6.1.1).

| File | Source | Licence |
|---|---|---|
| `grays-1918-brachial-plexus.pdf` | Henry Gray, *Anatomy of the Human Body*, 20th ed. (1918) | Public domain in the US |
| `wikipedia-brachial-plexus.pdf` | English Wikipedia, "Brachial plexus" | CC BY-SA 4.0 |

## grays-1918-brachial-plexus.pdf

- **Source:** Henry Gray, *Anatomy of the Human Body*, 20th edition, revised and edited by Warren H. Lewis, Lea & Febiger, Philadelphia, 1918. Section "The Brachial Plexus" in Neurology, "The Cervical Nerves".
- **Licence:** public domain in the US (published 1918).
- **Taken from:** a Word re-typeset of the 1918 text (`Prep/GreysAnatomy.pdf`), PDF pages 2539 to 2573: 35 pages, about 40,000 characters. That is printed pages 930 to 944 of the 1918 edition, from the start of "The Brachial Plexus" text to the end of the deep branch of the radial nerve; the last page ends with the heading "The Thoracic Nerves" that follows it.
- **What it covers:** roots, trunks, divisions and cords; the supraclavicular branches (dorsal scapular, long thoracic, suprascapular, nerve to the subclavius); and the infraclavicular branches (anterior thoracic, subscapular, thoracodorsal, axillary, musculocutaneous, medial cutaneous, median, ulnar and radial nerves). The range is longer than the planned 8 to 15 pages because the re-typeset pages are short, and a shorter cut would drop the median, ulnar and radial nerves.
- **Changes made:** pages cut out unchanged; the source file's metadata (author, creator) replaced with the book's title and author. The re-typeset has OCR slips (for example "tiie" for "the"); they are left as they are.

## wikipedia-brachial-plexus.pdf

- **Source:** "Brachial plexus", English Wikipedia, revision 1369216793 (13 Aug 2026): <https://en.wikipedia.org/w/index.php?title=Brachial_plexus&oldid=1369216793>. Authors: Wikipedia contributors (history: <https://en.wikipedia.org/w/index.php?title=Brachial_plexus&action=history>).
- **Licence:** [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). This PDF is an adaptation and is shared under the same licence.
- **Retrieved:** 10 Dec 2026, through the MediaWiki API (plain-text extract plus the parsed HTML of the same revision for its two tables).
- **Text only, images omitted:** no images, figures or the diagram are included, since they carry their own licences.
- **Changes made:**
  - The two tables (branches by cord; terminal branches by sensory and muscular supply) are rewritten as one sentence-like line per row.
  - Dropped: the empty "Diagram", "In anaesthetics" and "Additional images" sections, the references and bibliography, "See also" and "External links".
  - Dropped the table key sentence ("Bold indicates ... Italics indicate ...") and two phrases that pointed at table formatting: "(indicated in italics)" and "The five on the left are considered" (now "Five of them are considered").
  - Two spacing fixes ("nerve(also" and " ,"), and a "; " separator between list items or paragraphs inside a table cell (plus one added by hand in the musculocutaneous row).
  - An attribution line (title, revision, licence, these changes) added at the top of the PDF.

## Overlap

Both documents describe the five roots (C5 to T1), the upper, middle and lower trunks, the anterior and posterior divisions, the lateral, medial and posterior cords named by their relation to the axillary artery, and the same branches: long thoracic, suprascapular, subscapular, thoracodorsal, axillary, musculocutaneous, median (lateral and medial roots), ulnar and radial nerves, with their root values and the muscles they supply.

## How to demo

1. Start the app with the real providers (`LLM_PROVIDER=Anthropic` and `EMBEDDING_PROVIDER=Voyage` with their keys; see the root README). With the default Fake providers the questions are canned, so they don't show the overlap.
2. In **Library**, upload both PDFs and wait until both show Ready. New mock draws on every Ready document, so delete any others first.
3. In **New mock**, choose the number of questions and select **Generate**.
4. Sit it, submit, and open the review. Look for a question whose sources link to **both** documents, for example on the cords, the roots of the median nerve, or the muscles supplied by the musculocutaneous nerve. Open each source link to show the passage.

## Rebuilding the files

The scripts in `tools/` need Python 3 with PyMuPDF (`pymupdf`) and `reportlab`.

- `python -I demo/tools/extract_grays.py Prep/GreysAnatomy.pdf demo/grays-1918-brachial-plexus.pdf`
- Fetch the two API responses named in `tools/render_wikipedia.py` (any HTTP client, a generic User-Agent), then `python -I demo/tools/render_wikipedia.py article.json parse.json demo/wikipedia-brachial-plexus.pdf "10 Dec 2026"`. The revision is pinned, so the content stays the same; the last argument is the retrieval date for the attribution line (default: today).

`tests/ProMoq.UnitTests/DemoDocumentTests.cs` checks that the app's extractor (PdfPig) reads the plexus text from both files.
