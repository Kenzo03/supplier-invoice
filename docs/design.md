# Supplier Invoice Portal: design

Unit4 Technical Consultant assessment, Scenario B (supplier invoice with currency conversion).
Budget: up to 8 hours. Submit by Thu 3 Dec 2026, 19:15 WIB.

## Intent

Show a realistic ERP integration: the user enters a supplier invoice, the portal gets the exchange rate for the invoice date from a public API, validates and transforms it into a fictional ERP supplier invoice record, and stores it. The demo must show success, failure (bad input, API down) and duplicate prevention.

Unit4 uses C# and .NET. I am new to .NET (my background is Laravel/PHP and Node.js), so I chose .NET on purpose and keep the scope small enough to understand every line.

## Diagrams

- [Architecture](diagrams/architecture.html): components and connections.
- [Processing flow](diagrams/processing-flow.html): `POST /api/invoices`, with every exit.
- [Data model](diagrams/data-model.html): the fictional ERP tables.

## Goals

- Success, failure and duplicate scenarios, all demonstrable live.
- Input validation, response validation, error handling, basic logging.
- Clear docs: approach, architecture, data model, decisions, assumptions, limitations, AI usage, testing.

## Non-goals

- Authentication and roles (would sit behind the ERP login in production).
- Screens to maintain master data (suppliers are seeded).
- Cloud deployment, multi-company, approval workflow, posting to a ledger.
- Manual exchange-rate override (the rate always comes from the API).
- Closed accounting periods (any past date back to 1999-01-04 is accepted).

## Anti-goals (failure even if it "works")

- Code I can't explain in the interview.
- Duplicate check that only runs in application code (race condition).
- Money calculated with floating point.

## Stack

- .NET 10 Minimal API (one ASP.NET Core project).
- EF Core with SQLite (a local file, no server to install).
- One static HTML page, plain JavaScript (`fetch`), own small CSS. No frontend framework or CSS library.
  - AI suggested Pico.css; rejected because the project is archived (v2.1.1 final release).
- xUnit for tests.

Approaches considered: Minimal API + plain page (chosen: closest to how I work in Laravel/Express, smallest .NET surface, and the API can be demoed on its own); Razor Pages (more .NET concepts to learn and defend); Blazor (too much new material for 8 hours).

## External API: Frankfurter

- `GET https://api.frankfurter.dev/v1/currencies`: list of supported currency codes.
- `GET https://api.frankfurter.dev/v1/{date}?base={invoiceCurrency}&symbols={baseCurrency}`
  - Example: `/v1/2026-11-28?base=USD&symbols=EUR` returns `{"amount":1.0,"base":"USD","date":"2026-11-27","rates":{"EUR":0.91266}}`.
  - Weekends and holidays return the previous working day's rate (note `date` is 27 Nov for a 28 Nov request). The record stores both the invoice date and the rate date.
- Source is ECB reference rates; no API key.

## Fictional ERP data model

**Supplier** (master data, seeded)
- `Id`, `Code` (unique, e.g. `SUP-001`), `Name`.

**Currency** (master data, synced from Frankfurter)
- `Code` (PK, 3 letters), `Name`.
- Synced at startup. If the API is down at startup, the existing table is kept and a warning is logged.

**Company base currency**: selected on the invoice form from the synced currencies. The selector defaults to `Company:BaseCurrency` in `appsettings.json` (`EUR`), and the selected code is stored with each invoice.

**SupplierInvoice** (the ERP record)
- `Id`, `SupplierId` (FK), `InvoiceNumber`, `InvoiceDate`
- `Currency`, `Amount` (decimal)
- `BaseCurrency`, `ExchangeRate` (decimal), `RateDate`, `BaseAmount` (decimal, 2 dp)
- `RateSource` (`Frankfurter/ECB` or `SameCurrency`)
- `CreatedAt`
- **Unique index on (`SupplierId`, `InvoiceNumber`)**, case-insensitive. This is the duplicate rule: one supplier never sends the same invoice number twice.

**IntegrationLog** (processing status)
- `Id`, `Timestamp`, `SupplierId`, `InvoiceNumber`, `Outcome` (`Created`, `ValidationFailed`, `Duplicate`, `ApiUnavailable`, `ApiInvalidResponse`), `Message`, `DurationMs`, `InvoiceId` (nullable).

## Processing flow (`POST /api/invoices`)

1. **Validate input** (return 400 with field errors):
   - Supplier exists.
   - Invoice number required, trimmed, max 50 characters.
   - Invoice and company base currencies are in the Currency table.
   - Amount > 0, max 2 decimals.
   - Invoice date required, not in the future, not before 1999-01-04 (start of ECB data).
2. **Duplicate pre-check**: if (supplier, invoice number) exists, return 409 with the existing record. Friendly message, no API call wasted.
3. **Get the rate**:
   - Same currency as base: rate 1, no API call.
   - Otherwise call Frankfurter. Timeout 5 seconds, one retry on timeout, network error or 5xx.
4. **Validate the response** (return 502 if invalid): JSON parses; `base` matches; the requested rate exists and is > 0; `date` is not after the invoice date.
5. **Transform**: `BaseAmount = round(Amount × Rate, 2, away from zero)`, using `decimal`.
6. **Store**: insert the record. If the unique index fails (two submits at the same moment), catch it and return 409. The index is the last guard.
7. **Log** every attempt to IntegrationLog and to the console (`ILogger`).

Error responses: 400 validation, 409 duplicate, 502 invalid API response, 503 API unavailable or timed out. Each has a clear message for the user.

## Endpoints

- `GET /api/suppliers`, `GET /api/currencies`
- `POST /api/invoices`, `GET /api/invoices`
- `GET /api/logs`
- `GET /` serves the page.

## UI (one page)

- Form order: supplier; invoice number and invoice date; company base currency; invoice currency and exchange rate; invoice amount; base amount. The page previews the exchange rate and converted amount before submission.
- Result panel: green (created, with rate, rate date and base amount) or red (the error message).
- Table of saved invoices. Table of the processing log.

## Demo of the API failure case

Start the app with a wrong API address. No test-only code in the processing path.

- API down (fast, ~0.6 s): `dotnet run --project src/InvoicePortal --Frankfurter:BaseUrl=http://frankfurter.invalid/` (the `.invalid` domain never resolves).
- Real timeout (~10 s: 5 s timeout, retry, 5 s again): `--Frankfurter:BaseUrl=http://10.255.255.1/` (an address that never answers).
- Avoid `http://localhost:9` on Windows: refused connections are retried by the OS and take ~9 s.

## Testing

xUnit, about 8 tests:
- Validation rules (good input, each bad field).
- Conversion and rounding.
- Duplicate: second insert of the same supplier and invoice number is rejected (SQLite in-memory).
- Frankfurter client with a fake HTTP handler: success, timeout, 500, malformed JSON, missing rate.
- Plus a `requests.http` file for manual API calls.

## Project tree

```
unit4-invoice-portal/
  README.md                 how to run, demo steps, summary
  docs/
    design.md               this file
    AI_USAGE.md             AI log: asked, accepted, modified, rejected, how validated
  InvoicePortal.slnx
  src/InvoicePortal/
    Program.cs              setup + endpoints
    appsettings.json        base currency, API URL, timeout
    requests.http           manual API calls
    Data/                   AppDbContext, entities, seed
    Integration/            FrankfurterClient
    Invoices/               InvoiceService, validation
    wwwroot/                index.html, app.js, styles.css
  tests/InvoicePortal.Tests/
```

## Assumptions and limitations

- Database created with `EnsureCreated` and seeded at startup (no migrations; fine for a demo).
- All amounts rounded to 2 decimals, including zero-decimal currencies like JPY (limitation, noted).
- ECB rates are reference rates, not bank rates.
- Single user, local only.

## Future extensions (designed, not built)

**Supplier contract rates.** Many companies agree a fixed exchange rate with a supplier for a period. Left out to stay inside the 8-hour scope, and because a contract-rate invoice skips the API integration this assessment is about.

- New master table **SupplierContractRate**: `SupplierId`, `Currency`, `Rate` (decimal), `ValidFrom`, `ValidTo`.
- Rate lookup order:
  1. Invoice currency equals base currency: rate 1.
  2. A contract rate for this supplier and currency is valid on the invoice date: use it, no API call.
  3. Otherwise: Frankfurter.
- `SupplierInvoice.RateSource` already exists, so it becomes `Contract`. No change to the invoice table.
- Validation: rate > 0; contracts for the same supplier and currency must not overlap in time.

**Manual rate override.** Allow a user to type a rate (e.g. the bank's actual rate), with a required reason and an audit trail of who changed it. `RateSource` becomes `Manual`.

## Left to the builder

- Exact class and file names inside each folder.
- Exact wording of messages.
