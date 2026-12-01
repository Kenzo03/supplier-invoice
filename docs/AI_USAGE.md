# AI usage log

I used Claude (Claude Code, in the terminal) throughout: planning, design, building, testing and documentation. I am new to .NET, so AI also helped me learn the stack. I reviewed every suggestion before keeping it, and I can explain every line in this repository.

Each entry: what I asked, what AI suggested, what I did with it (accepted, modified or rejected), and how I checked it.

## Planning and design

- **Scenario choice.** Asked AI to compare the three scenarios. It recommended B (supplier invoice) because it matches my ERP finance background and has natural duplicate and rounding cases. **Accepted.**
- **Stack.** AI first recommended Laravel (my strongest stack) for lower risk. I chose .NET instead because Unit4 uses C#/.NET. AI then proposed a small surface: Minimal API, EF Core SQLite, plain HTML/JS. **Accepted**, with a fallback to Laravel if the Tuesday checkpoint failed.
- **CSS library.** AI suggested Pico.css for quick styling. I checked the Pico website and found the project is no longer maintained (v2.1.1 is the final release). **Rejected**; wrote a small stylesheet instead, so the solution has no unmaintained dependency.
- **Frankfurter behaviour.** AI said weekend dates return the previous working day's rate. **Checked** by calling the API: a request for Saturday 2026-11-28 returned `"date":"2026-11-27"`. This is why the record stores both the invoice date and the rate date.
- **Scope.** I asked about supplier contract rates. AI proposed a design (contract-rate table checked before the API). I decided to **design it but not build it**, to stay inside the 8-hour scope. It is in `docs/design.md` under Future extensions.

## Build

- **Package version.** `dotnet add package Microsoft.EntityFrameworkCore.Sqlite` picked version 11.0.0, which needs .NET 11. **Modified**: pinned 10.0.15 to match .NET 10.

## Testing

- **Proving a test works.** For the case-insensitive duplicate test, I removed `NOCASE` from the model on purpose and confirmed the test failed, then put it back. A test that can't fail proves nothing.

- **Retry logic.** For the Frankfurter client, I temporarily set retries to zero and confirmed the two retry tests failed, then restored it.
- **Retry rules.** AI's design retries timeouts, network errors and 5xx, but not 4xx. **Accepted**, because a 4xx (e.g. unknown currency) gives the same answer every time, so retrying only wastes time. A test checks a 404 is called exactly once.

- **Rounding.** AI pointed out that .NET's `Math.Round` uses banker's rounding by default (10.005 → 10.00). **Accepted** the explicit `MidpointRounding.AwayFromZero` (10.005 → 10.01), the usual commercial rule. Checked by switching to `ToEven` on purpose: the midpoint test failed.

- **Race condition test.** Testing two submits "at the same moment" is hard. AI proposed letting the fake HTTP call save the same invoice through a second database context, which simulates another request finishing while ours waits for the exchange rate. **Accepted.** Checked by disabling the unique-index catch on purpose: only that test failed.

- **Bug found by running it, not by the tests.** The first real run printed `1000,00 USD = 912,66 EUR` because my PC uses Indonesian regional settings. The unit tests had passed because they only checked stored numbers. Wrote a test that runs under the `id-ID` culture, watched it fail, then fixed the message with `CultureInfo.InvariantCulture`. Lesson: AI-generated code that passes its own tests still needs a real run.
- **Demo setup.** AI first proposed `http://localhost:9` to simulate the API being down. On Windows that took 8.7 seconds, because the OS retries refused connections. Measured it, then **modified** the demo to use `http://frankfurter.invalid/` (0.6 seconds).

- **Bugs found in the browser.** Testing the page showed log times 7 hours off: SQLite drops the "UTC" marker on dates. Wrote a failing test, then added a converter that marks stored times as UTC. Also found the wide table made the whole page scroll sideways; fixed in CSS.

- **Form improvements after my own review** (I asked for these after trying the page):
  - *Thousand separators.* A `type="number"` field can't show them, so AI changed it to a text field that formats on leaving the field. I made sure formatting never rounds what was typed (10.005 stays 10.005), so the server's 2-decimal rule still applies. A value that isn't a number is caught in the browser; every business rule stays on the server.
  - *Rate preview.* I asked to see the rate before submitting. AI added `GET /api/rates`, reusing the same validation and the same Frankfurter call, but storing nothing. Test-first: 4 tests failed before the code existed. AI's first wording said "no ECB rate on 2026-11-30" for today; that was wrong (ECB publishes around 16:00 CET), so I **changed** it to "latest rate up to 2026-11-30".
  - *Server message format* changed to `1,234,567.50` to match the page; the test was updated first and failed before the change.

## Documentation

- **README and diagrams.** AI drafted the README and the three diagrams from the design document. I checked every claim in the README against the code and the test list, and every number in the demo script against a real run.

## Follow-up against the assessment brief

- **Company base currency input.** Codex compared the portal with the supplied Option B brief and identified that base currency was only shown as a read-only setting. I chose to follow the brief literally: the form now lets the user select it, the rate preview and invoice submission use that selection, and it defaults to the configured company currency. The existing API default remains for callers that omit the field. The change was reviewed against the brief; automated tests were not rerun for this follow-up.
- **Amount formatting while typing.** I asked Codex to show thousand separators during entry. It added grouping on each input while preserving the caret and leaving incomplete or invalid edits untouched; blur formatting still adds two decimal places without rounding extra precision. I checked the behavior in the running form.
- **Invoice form order and converted total.** I asked Codex to move the invoice date directly after the invoice number and show the converted base-currency total. The page now previews the total using the exact decimal rate text and the same two-decimal, away-from-zero rounding rule as the server; it does not save anything until submit.

