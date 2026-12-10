"""Cut the brachial plexus section out of the Gray's Anatomy (1918) PDF.

Usage: python -I extract_grays.py <GreysAnatomy.pdf> <out.pdf>

Needs PyMuPDF (pip install pymupdf). Pages are 1-based and inclusive.
Strips the source document's metadata so no personal details travel with the extract.
"""
import sys

import fitz  # PyMuPDF

FIRST_PAGE = 2538  # Fig. 807, plan of the brachial plexus; the text starts on 2539
LAST_PAGE = 2573   # end of the deep branch of the radial nerve

src = fitz.open(sys.argv[1])
out = fitz.open()
out.insert_pdf(src, from_page=FIRST_PAGE - 1, to_page=LAST_PAGE - 1)
out.set_metadata({
    "title": "Gray's Anatomy (1918): The Brachial Plexus",
    "author": "Henry Gray",
    "subject": "Anatomy of the Human Body, 20th ed. (1918), public domain in the US",
    "keywords": "",
    "creator": "",
    "producer": "",
    "creationDate": "",
    "modDate": "",
})
out.del_xml_metadata()
out.save(sys.argv[2], garbage=4, deflate=True, clean=True)
print(f"wrote pages {FIRST_PAGE}-{LAST_PAGE} ({out.page_count} pages) to {sys.argv[2]}")
