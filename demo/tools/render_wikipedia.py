"""Render the Wikipedia "Brachial plexus" article as a text-only PDF.

Usage: python -I render_wikipedia.py <article.json> <parse.json> <out.pdf> [retrieved-date]

The retrieval date goes in the attribution line; it defaults to today (e.g. "10 Dec 2026").

Inputs (fetch with any HTTP client and a generic User-Agent):
  article.json  api.php?action=query&format=json&formatversion=2&revids=1369216793
                &prop=extracts|revisions&explaintext=1&exsectionformat=wiki&rvprop=ids|timestamp
  parse.json    api.php?action=parse&format=json&formatversion=2&oldid=<revid>&prop=text|revid
                &disableeditsection=1   (only its two tables are used)

Needs reportlab. Images are never fetched or embedded; tables become one line per row.
"""
import html
import json
import re
import sys
from datetime import date
from html.parser import HTMLParser

from reportlab.lib.pagesizes import A4
from reportlab.lib.styles import getSampleStyleSheet
from reportlab.lib.units import mm
from reportlab.platypus import Paragraph, SimpleDocTemplate, Spacer

TITLE = "Brachial plexus"
DROP_SECTIONS = {"Diagram", "In anaesthetics", "Additional images", "References", "Bibliography", "External links", "See also"}
DROP_LINES = {
    "Bold indicates primary spinal root component of nerve. Italics indicate spinal roots that frequently, "
    "but not always, contribute to the nerve."
}

# Wording that pointed at table formatting (italics, column order) which a text-only rendering loses,
# plus two spacing fixes. Recorded as "changes made" in demo/README.md.
REPLACEMENTS = {
    " (indicated in italics)": "",
    "The five on the left are considered": "Five of them are considered",
    "nerve(also": "nerve (also",
    " ,": ",",
}


class TableParser(HTMLParser):
    """Collects the text of every cell of every wikitable, skipping <style> and <sup> (reference marks)."""

    def __init__(self):
        super().__init__()
        self.tables, self._row, self._cell = [], None, None
        self._depth, self._skip = 0, 0

    def handle_starttag(self, tag, attrs):
        if tag == "table" and "wikitable" in (dict(attrs).get("class") or ""):
            self._depth += 1
            self.tables.append([])
        elif self._depth and tag in ("style", "sup"):
            self._skip += 1
        elif self._depth and tag == "tr":
            self._row = []
        elif self._depth and tag in ("td", "th"):
            self._cell = []
        elif self._depth and tag in ("br", "li", "p") and self._cell is not None:
            self._cell.append("; ")

    def handle_endtag(self, tag):
        if tag == "table" and self._depth:
            self._depth -= 1
        elif self._depth and tag in ("style", "sup"):
            self._skip -= 1
        elif self._depth and tag in ("td", "th") and self._cell is not None:
            self._row.append(" ".join("".join(self._cell).split()).strip(" ;"))
            self._cell = None
        elif self._depth and tag == "tr" and self._row is not None:
            self.tables[-1].append(self._row)
            self._row = None

    def handle_data(self, data):
        if self._depth and not self._skip and self._cell is not None:
            self._cell.append(data)


def tidy(text):
    text = text.replace("forearm Innervates", "forearm; Innervates")  # source cell has no separator here
    text = re.sub(r"\s+([,.;:)])", r"\1", text)
    return re.sub(r"\(\s+", "(", text)


def branch_lines(table):
    # Columns: From, Nerve, Roots, Muscles, Cutaneous
    lines = []
    for row in table[1:]:
        if len(row) < 5:
            continue
        frm, nerve, roots, muscles, skin = (tidy(c) for c in row[:5])
        line = f"{nerve[0].upper() + nerve[1:]} (from the {frm}; roots {roots})."
        if muscles not in ("", "-"):
            line += f" Muscles: {muscles}."
        if skin not in ("", "-"):
            line += f" Cutaneous: {skin}."
        lines.append(line.replace("..", "."))
    return lines


def terminal_lines(table):
    # Columns: Terminal branch, Sensory innervation, Muscular innervation
    return [
        f"{tidy(r[0])[0].upper() + tidy(r[0])[1:]}. Sensory: {tidy(r[1])}. Muscular: {tidy(r[2])}."
        for r in table[1:] if len(r) >= 3
    ]


def sections(extract):
    """Yields (level, heading, paragraphs) from an exsectionformat=wiki plain-text extract."""
    level, heading, body = 0, None, []
    for raw in extract.split("\n"):
        line = raw.strip()
        m = re.fullmatch(r"(=+)\s*(.*?)\s*=+", line)
        if m:
            yield level, heading, body
            level, heading, body = len(m.group(1)), m.group(2), []
        elif line and line not in DROP_LINES:
            for old, new in REPLACEMENTS.items():
                line = line.replace(old, new)
            body.append(line)
    yield level, heading, body


def main(article_path, parse_path, out_path, retrieved=None):
    retrieved = retrieved or f"{date.today():%d %b %Y}".lstrip("0")
    page = json.load(open(article_path, encoding="utf-8"))["query"]["pages"][0]
    rev = page["revisions"][0]
    parsed = json.load(open(parse_path, encoding="utf-8"))["parse"]
    if parsed["revid"] != rev["revid"]:
        sys.exit(f"revision mismatch: {parsed['revid']} != {rev['revid']}")
    tp = TableParser()
    tp.feed(parsed["text"])
    branches, terminals = tp.tables[0], tp.tables[1]

    styles = getSampleStyleSheet()
    body, small = styles["BodyText"], styles["Italic"]
    heads = {1: styles["Title"], 2: styles["Heading2"], 3: styles["Heading3"], 4: styles["Heading4"]}
    permalink = f"https://en.wikipedia.org/w/index.php?title=Brachial_plexus&oldid={rev['revid']}"
    esc = html.escape

    story = [Paragraph(TITLE, heads[1]), Paragraph(
        f"From Wikipedia, the free encyclopedia. Article \"{TITLE}\", revision {rev['revid']} "
        f"({rev['timestamp'][:10]}), {esc(permalink)}. Licensed under CC BY-SA 4.0 "
        "(https://creativecommons.org/licenses/by-sa/4.0/). Text only: images, the diagram, references "
        f"and external links are omitted, and tables are rewritten as one line per row. Retrieved {retrieved}.",
        small), Spacer(1, 4 * mm)]

    skipping_level = None
    for level, heading, paras in sections(page["extract"]):
        if heading is not None:
            if skipping_level is not None and level > skipping_level:
                continue
            skipping_level = None
            if heading in DROP_SECTIONS:
                skipping_level = level
                continue
            story.append(Paragraph(esc(heading), heads[min(level, 4)]))
        for p in paras:
            story.append(Paragraph(esc(p), body))
        if heading == "Branches":
            story += [Paragraph(esc(line), body) for line in branch_lines(branches)]
        if heading == "Function":
            story += [Paragraph(esc(line), body) for line in terminal_lines(terminals)]

    doc = SimpleDocTemplate(out_path, pagesize=A4, title=f"{TITLE} (Wikipedia)",
                            author="Wikipedia contributors", subject="CC BY-SA 4.0",
                            creator="", producer="", leftMargin=20 * mm, rightMargin=20 * mm)
    doc.build(story)
    print(f"wrote revision {rev['revid']} to {out_path}")


if __name__ == "__main__":
    main(*sys.argv[1:5])
