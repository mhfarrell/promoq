# ProMoq end-to-end tests

Playwright for .NET on NUnit (`PageTest` fixtures), with FluentAssertions 7.x. They cover the main journeys (S6.2.3), the
Library delete dialog's keyboard path (HANDOFF C2), the 360px layout check and returning from a source to its question.

## What they need
- **Docker:** a `pgvector/pgvector:pg17` container starts through Testcontainers, once per run. Each test fixture gets
  its own database on it, so fixtures never share data.
- **Playwright's Chromium:** a one-off install per machine, per Playwright version. Build the project first, which
  writes the install script next to the test assembly:

  ```sh
  dotnet build tests/ProMoq.E2ETests
  powershell -File tests/ProMoq.E2ETests/bin/Debug/net10.0/playwright.ps1 install chromium
  ```

  `pwsh` works the same where PowerShell 7 is installed. On Linux CI, add `--with-deps` to install the system
  libraries too.

Nothing else: the tests host the app themselves, on Kestrel at a free loopback port (`WebApplicationFactory.UseKestrel(0)`,
new in .NET 10), with both AI providers on Fake. No test calls Claude or Voyage.

## Run

```sh
dotnet test tests/ProMoq.E2ETests
```

Don't build with `-p:SkipTailwind=true`: the pages need the built CSS, and the 360px checks measure the real layout.
Set `HEADED=1` to watch the browser, or `BROWSER=firefox` / `webkit` after installing those browsers.
Set `E2E_CPU_THROTTLE=4` (Chromium only) to run every page at a quarter of the CPU speed, as a slow-machine check.

**Solution-wide runs:** every test here is in the NUnit category `E2E`, and needs Docker plus the Chromium install
above. A solution-wide `dotnet test` runs them too; on a machine without Chromium, leave them out:

```sh
dotnet test ProMoq.slnx --filter "TestCategory!=E2E"
```

## How the tests stay deterministic
- **Two-document citations:** the Fake generator cites the seed passage and its nearest neighbour, and the Fake
  embedder gives identical text identical vectors. The journey uploads two PDFs with the same pages, so each
  passage's nearest neighbour is its twin in the other document, and every question cites both documents.
- **Seeded randomness:** `IRandomSource` is replaced with a fixed seed, so seed picks and option orders repeat.
- **Interactivity:** pages prerender, and a click before the Blazor circuit is up is lost. Every full page load goes
  through `GotoInteractiveAsync`, which waits until Routes has rendered interactively: an init script marks the
  prerendered app header when the `_blazor` socket opens, and the gate waits until that header has been replaced (a
  render batch alone could be HeadOutlet's). Uploads also wait until the `InputFile` is wired to the circuit.
- **No sleeps for page state:** Playwright's `Expect(...)` auto-waits. Only seeding through the app's services polls
  (document processing, mock generation), with a deadline.
