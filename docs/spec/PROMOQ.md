# ProMoq: professional mock exams (draft spec, 7 Dec 2026)

**One line:** upload your own study material as PDFs, tell ProMoq which exam you're sitting, and it generates multiple-choice mock exams at that exam's level and structure. It then marks you and shows your strong and weak areas.

**Positioning:** existing question banks are fine. ProMoq is a mock-exam engine for **your material and your exam**. Medicine is the demo domain.

---

## User flow
1. **Choose an exam:** search the catalogue (e.g. "PLAB 1"). If it's not there, describe it or upload a sample paper, and ProMoq drafts the structure for you to confirm.
2. **Upload sources:** one or more PDFs (textbook chapters, lecture notes, guidelines).
3. **Generate a mock:** N questions, matching the exam's format, level and topic weighting.
4. **Take it:** timed or untimed.
5. **Results:** a score, a breakdown by topic and by difficulty, and each answer with **the source passage it came from**.
6. **Next mock:** optionally weighted towards your weak topics.

---

## Difficulty: two separate settings
| Setting | Values | What it controls |
|---------|--------|------------------|
| **Academic level** (set by the exam) | Undergraduate · Postgraduate/Masters · Doctorate · Professional licensing · Specialist/membership | Assumed knowledge, vocabulary, how much is given in the question |
| **Thinking skill** (Bloom's levels, per question) | Recall · Understand · Apply · Analyse | How the question is written. Recall: "Which nerve…". Apply: "A 45-year-old presents with… which nerve is most likely injured?" |

- **School levels are out of scope.** That's primary, secondary and college.
- **Doctorate stays in.** The thesis and viva are out of scope, but many doctorates include exams:
  - **US professional doctorates** (MD, PharmD, DPT, DDS) are full of multiple-choice exams. USMLE Step 1 is sat during an MD.
  - **Taught modules** in UK professional doctorates (EdD, DBA, DClinPsy) and in doctoral training programmes.
  - **Qualifying and comprehensive exams** in US PhDs. These are usually essay or oral, so they're a poor fit for multiple choice.

  Because the level belongs to the exam, a doctorate-level exam simply has higher assumed depth and a more Apply/Analyse-heavy skill mix.
- **Why two settings:** the **mix of thinking skills** is what actually makes multiple-choice questions harder. Each exam in the catalogue stores its level plus a target mix (e.g. licensing: 20% recall, 50% apply, 30% analyse). Every generated question is tagged with one skill level, so results can show *"strong on recall, weak on applying it"*.

---

## Exam catalogue
A database table, seeded for medicine, which **grows when users add exams**.

| Field | Example |
|-------|---------|
| name, aliases | "PLAB 1"; "PLAB part 1" |
| awarding body, domain | GMC; medical |
| academic level, thinking-skill mix | professional licensing; mix as above |
| format | single best answer, *n* options, *n* questions, time limit |
| blueprint | topic list with weights (official content map where one exists) |
| source URL, last verified | link to the official page, date |

- **Medical seed list (to verify):** PLAB 1, UKMLA AKT, MRCP(UK) Part 1, MRCS Part A, USMLE Step 1, plus a generic "medical school anatomy" entry.
- **Seeding rule:** every format detail must come from the **official** body's page, with a source URL and a verified date. **Don't use third-party topic percentages**, because they're often invented.
- **Lookup:** fuzzy matching on name and aliases.
- **Exams not in the catalogue:**
  - the user describes the exam, and a model fills in a draft of the catalogue fields (checked against the schema)
  - or a model infers the structure from an uploaded sample paper
  - **the user confirms the draft before it's saved**

---

## Pipeline (AI only where it adds value)
| Stage | AI? | Notes |
|-------|-----|-------|
| PDF → text → chunks (keeping headings and page numbers) | No | PyMuPDF. Page numbers allow "see p. 412" citations |
| Embed chunks | Embeddings | Local model (`nomic-embed-text` via Ollama). Stored in `sqlite-vec` or `pgvector` |
| Map topics in the blueprint to chunks | Retrieval + light LLM tagging | Gives each topic enough source passages |
| **Generate questions** | LLM | One question per retrieved passage at a target thinking skill. Output fits a schema: question, options, answer, explanation, **source chunk ID** |
| **Check questions** | A second model | Is the answer correct according to the cited passage? Is there exactly one best answer? Are the wrong options plausible? Does it match the target skill level? Failures are regenerated or sent to a review queue |
| Store in the question bank | No | Generated once per source and exam, reused across mocks |
| Build the mock, mark it, analyse results | **No** | Pure code and SQL: sample to the blueprint, score, break down by topic and skill. Fully testable |

**Cost design:** generation is a **one-off batch job per upload**. Taking a mock needs **no model**, so it's free to serve and can't make things up during the demo.

**Quality numbers to report:** questions generated, % passing the check, failure reasons, and agreement between the model's answer key and a spot check by your mate.

---

## Sources, licensing and privacy
- **User uploads** are private to the user. The user is responsible for having the right to use them. Nothing they upload goes into the public repo or the demo.
- **Demo dataset:** must **allow AI processing**. That rules out OpenStax A&P, which forbids it. Candidates:
  - **Gray's Anatomy, 1918 edition:** public domain in the US. UK status unverified, and it's dated.
  - **Wikipedia anatomy articles:** CC BY-SA, with attribution.
- **Medical disclaimer:** "a study aid, not clinical guidance".

---

## Thursday cut line (about 3.5 evenings including overhead)
**In:**
- one exam from the catalogue plus "describe your exam"
- multiple PDF uploads
- generation with the check
- a single-best-answer mock
- results by topic and by thinking skill
- source citations

**Out (stretch):**
- targeting weak areas
- inferring the structure from a sample paper
- timed mode
- user accounts (single user to start)
- the full catalogue seed (2–3 exams first)

## Open decisions
Superseded by the BACKLOG.md decisions and "Out of scope" (9 Dec 2026).

1. **Stack:** Python (FastAPI) has the best PDF and RAG libraries. .NET matches the job spec.
2. **Generation model** that is free to run: local Ollama, Gemini free tier, or bring-your-own-key Claude. **Decide after the spike.**
3. **Hosting:** generation is a heavy batch job. Run it locally or as a background job, and host the mock-taking app free.
4. **Your mate's exam:** sets the first catalogue entry and the demo blueprint.

## Spike first (about 20 min)
Take one Gray's chapter (e.g. the upper limb) and generate 10 questions at "apply" level with the free model, then run the check. **If question quality isn't presentable, change the model choice before building anything.**
