# ProMoq

Generate mock multiple-choice exams from your own study material.

See `docs/spec/PROMOQ.md` for the spec.

## Run it
Requires Docker.

```sh
docker compose up --build   # app at http://localhost:8080 (set WEB_PORT to use another host port)
```

No configuration is needed. The defaults `LLM_PROVIDER=Fake` and `EMBEDDING_PROVIDER=Fake` serve canned questions and local vectors, so it runs at zero cost with no API keys. For real generation set `LLM_PROVIDER=Anthropic` + `LLM_API_KEY`, and `EMBEDDING_PROVIDER=Voyage` + `VOYAGE_API_KEY`. Optional: `VOYAGE_REQUESTS_PER_MINUTE` (default `2000`) and `VOYAGE_TOKENS_PER_MINUTE` (default `8000000`), the Voyage tier 1 pacing for `voyage-4`; lower them if your Voyage account has smaller limits. An account without a payment method needs `3` and `10000`: with higher pacing, the first 429 that says so fails the upload at once with that reason, rather than crawling for hours. Any other 429 is waited out: processing slows its pacing, and a document fails if 429s go on for `VOYAGE_RATE_LIMIT_WAIT` minutes (default `10`) with no request succeeding. Also optional: `LLM_MODEL` (default `claude-opus-5-5`), `LLM_EFFORT` (default `medium`; `low`, `high`, `xhigh` or `max`), `VOYAGE_MODEL` (default `voyage-4`) and `EMBEDDING_DIMENSIONS` (`1024`, fixed by the database migration). The effort must be one that `LLM_MODEL` supports, because `xhigh` and `max` are model-specific. An unsupported pair fails every call and shows as "No questions could be generated". Documents can only be used with the embedding provider and model that processed them. After changing `EMBEDDING_PROVIDER` or `VOYAGE_MODEL`, upload the documents again or reset with `docker compose down -v` (this deletes all documents and mocks). The database isn't exposed outside Docker and uses a local-only default password. To override settings, `cp .env.example .env` and edit (`.env` is gitignored).

ProMoq runs locally with Compose only; there is no live URL. The app binds to `127.0.0.1`, so it is reachable from this machine only.

Presenters: the two demo PDFs and the demo script are in `demo/README.md`.

## Technology

| Area | Technology | Why |
|---|---|---|
| Backend | C# / ASP.NET Core (current LTS .NET) | Typed, fast and well supported. Keeps the LLM provider and API keys server-side |
| UI | Blazor Interactive Server, Fluent UI Blazor | One language (C#) across the stack; components share models with the API |
| Styling | Tailwind CSS | Utility classes keep styling next to the markup; built by the Tailwind CLI |
| Database | PostgreSQL + pgvector | Free and open source; strong JSON support for exam structures and generated questions |
| AI | Claude (question generation and validation), Voyage AI (embeddings) | Semantic search across all uploaded documents; each provider sits behind its own interface so either can be swapped. `Fake` providers run everything with no keys |
| Data access | Entity Framework Core (Npgsql) | Code-first migrations give a versioned, reviewable schema |
| Unit and integration tests | xUnit, FluentAssertions 7.x, Moq | The LLM is always mocked, so tests are deterministic and free; integration tests run against a real Postgres in a container |
| End-to-end tests | Playwright for .NET (NUnit), FluentAssertions | Drives the real UI through the main journeys: upload, choose an exam, sit a mock, see results |
| Containers | Docker and Docker Compose | **How ProMoq runs.** The same image runs locally, in CI and when deployed; Compose adds Postgres (with pgvector) for one-command setup |
| Orchestration | Kubernetes (skeleton only) | Manifests in `deploy/k8s/` show the path to Kubernetes and are validated in CI, but aren't deployed. One container and a database don't need an orchestrator, and hosted Kubernetes isn't free. See `deploy/k8s/README.md` |
| CI/CD | GitHub Actions | Now: secret scan on every pull request, and Compose and Kubernetes config validated on change. Planned once the app exists: build, tests and image build |

### How it was built
Built with Claude Code as the primary tool, using Claude models only. The project's agent team, review skills and hooks are in `.claude/`, and the working rules are in `CLAUDE.md`.

Other tools: Voyage AI provides the embeddings at runtime (not used to build the app).

**Guardrails on the agent:** Claude Code works on feature branches and opens PRs into `dev`; only Matt merges into `main`. GitHub branch protection (PR required, CI secret scan required, no force pushes) is the hard layer. Hooks that block the agent from committing, pushing or merging to `main` and from skipping the secret scan are a **soft gate**: they catch mistakes, not a determined bypass, because they match command text and the agent uses the owner's GitHub login. The trade-off is explained in `CLAUDE.md` under "Guards are a soft gate".

### Contributor setup
Requires the .NET SDK, Docker and Node.js (for the Tailwind CLI and the git hooks).

```sh
git config core.hooksPath .githooks   # enables the pre-commit secret scan
```

Claude Code sessions in this repo enable it automatically.
