# ProMoq

Mock-exam engine: users upload their own study PDFs, pick an exam, and get generated MCQs with a checking step. Spec: `docs/spec/PROMOQ.md`.

## Rules for this repo
- Build with Claude models only (launch with `claude-direct`); disclose any other tool used.
- Log evidence for the five assessment criteria in `docs/evidence/`.
- `Prep/` is public ideation material. `Private/` (gitignored) holds the brief, recruiter email, job ad and brief breakdown; never commit those or any third-party contact details.
- Demo content must be licensed for LLM use (Gray's 1918 or Wikipedia; not OpenStax).

## Layout
- `src/`, `tests/`: application and tests
- `.claude/`: project agents, skills, hooks (`settings.json` wires hooks)
- `docs/spec/`: specs and plans; `docs/playbooks/`: reusable team workflows; `docs/evidence/`: interview evidence
