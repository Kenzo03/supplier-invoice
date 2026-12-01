# Supplier Invoice Portal

Unit4 Technical Consultant assessment, **Scenario B: supplier invoice with currency conversion**.

A small web portal that takes a supplier invoice, gets the exchange rate for the invoice date from the public [Frankfurter API](https://frankfurter.dev) (European Central Bank reference rates), converts the amount to the company base currency, and stores it as a record in a fictional ERP. Bad input, an unavailable API and duplicate invoices are all handled with clear messages and logged.

## Run it

Prerequisite: [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). No database server or API key needed.

```bash
dotnet test                                   # 48 tests, about 2 seconds
dotnet run --project src/InvoicePortal        # then open http://localhost:5071
```

On first start the app creates a local SQLite database (`src/InvoicePortal/invoices.db`), seeds four fictional suppliers and downloads the currency list from Frankfurter. Delete `invoices.db` to start again with no invoices.

## Demo script

| # | Do this | You should see |
|---|---|---|
| 1 | Supplier SUP-001, invoice `INV-1001`, currency USD, date 2026-11-28 (a Saturday). Watch the rate line under the date, then enter amount `1000` and submit | Rate line: `1 USD = 0.91266 EUR · ECB rate of 2026-11-27`. Green: created, 1,000.00 USD = 912.66 EUR, rate dated **2026-11-27** (weekend uses Friday's rate) |
| 2 | Submit the same invoice again, even as `inv-1001` | Amber: duplicate, not created. No call to Frankfurter |
| 3 | New invoice number, amount `0` | Red: field error under Amount, nothing stored |
| 4 | Stop the app, start it with `dotnet run --project src/InvoicePortal --Frankfurter:BaseUrl=http://frankfurter.invalid/`, submit a USD invoice | Red: "Exchange rate service is unavailable" (503) |
| 5 | Optional real timeout: `--Frankfurter:BaseUrl=http://10.255.255.1/` | Same message after about 10 s (5 s timeout, one retry, 5 s again) |

Every attempt appears in the **Processing log** table. `src/InvoicePortal/requests.http` has the same calls for the API without the page.

The form places supplier first, then invoice number and date, base currency, invoice currency and rate, invoice amount, and the converted base amount. It shows thousand separators while typing. The rate and base amount update from the selected currencies and date (`GET /api/rates?currency=USD&baseCurrency=EUR&date=2026-11-28`); the total uses the same two-decimal rounding as saving. While a rate is being fetched, the invoice-currency selector is disabled and is re-enabled when the current request completes, preventing currency changes during the lookup. The base currency selector defaults to `Company:BaseCurrency` and the selected value is saved with the invoice.

## How it works

```
Browser page ──JSON──▶ Minimal API ──▶ InvoiceService ──▶ SQLite (EF Core)
                                            │
                                            └──▶ FrankfurterClient ──HTTPS──▶ api.frankfurter.dev
```

`POST /api/invoices` runs these steps (see the [processing flow diagram](docs/diagrams/processing-flow.html)):

1. **Validate input:** supplier exists, invoice number required (max 50), invoice and base currencies in the synced list, amount > 0 with at most 2 decimals, date between 1999-01-04 (start of ECB data) and today. → **400** with field errors.
2. **Duplicate pre-check:** same supplier and invoice number, ignoring case. → **409**, no API call.
3. **Get the rate:** same currency as base: rate 1, no call. Otherwise Frankfurter with a 5 s timeout and one retry on timeout, network error or 5xx (not on 4xx). → **503** if unavailable.
4. **Validate the response:** JSON parses, base matches, rate present and > 0, rate date not after the invoice date. → **502** if not.
5. **Transform:** `BaseAmount = round(Amount × Rate, 2, away from zero)` with `decimal`.
6. **Store:** the **unique index** on (supplier, invoice number) is the final guard if two submits pass step 2 at the same moment. → **409**.
7. **Log:** every attempt, success or not, to the `IntegrationLog` table and the console. → **201** on success.

Diagrams: [architecture](docs/diagrams/architecture.html) · [processing flow](docs/diagrams/processing-flow.html) · [data model](docs/diagrams/data-model.html)

### Fictional ERP data model

- **Supplier** (master data, seeded): code, name.
- **Currency** (master data, synced from Frankfurter at startup; if the API is down the existing list is kept).
- **SupplierInvoice** (the ERP record): supplier, invoice number and date, currency and amount, base currency, exchange rate, **rate date**, base amount, rate source (`Frankfurter/ECB` or `SameCurrency`), created at. Unique per supplier + invoice number.
- **IntegrationLog**: timestamp, invoice, outcome (`Created`, `ValidationFailed`, `Duplicate`, `ApiUnavailable`, `ApiInvalidResponse`), message, duration.
- The base currency selector defaults from `Company:BaseCurrency` in `appsettings.json` (`EUR`); the user can choose a supported code for the invoice, and that choice is stored on the ERP record.

### Project layout

```
src/InvoicePortal/
  Program.cs              setup, startup, endpoints
  Data/                   entities, DbContext (unique index), seed data
  Integration/            FrankfurterClient (timeout, retry, response checks), CurrencySync
  Invoices/               InvoiceService (the flow), InvoiceValidator, Money
  wwwroot/                index.html, app.js, styles.css (no framework)
tests/InvoicePortal.Tests/  xUnit tests with in-memory SQLite and a fake HTTP handler
docs/                     design, diagrams, AI usage log, implementation plan
```

## Key decisions

- **.NET 10 Minimal API.** Unit4 uses C#/.NET, so I chose it even though my background is Laravel/PHP and Node.js. I kept the .NET surface small so I understand every line.
- **Duplicate check twice:** a pre-check for a friendly message and no wasted API call, plus a database unique index as the real guarantee against two simultaneous submits.
- **Retry only what can recover:** timeouts, network errors and 5xx are retried once. A 4xx gives the same answer every time, so it is not retried.
- **Store the rate date, not only the invoice date:** ECB publishes no rates on weekends and holidays, so a Saturday invoice uses Friday's rate. The record shows which.
- **Money is `decimal`, rounded away from zero.** .NET's default rounding is banker's rounding (10.005 → 10.00); invoices usually expect 10.01.
- **Currencies are master data in the database,** synced from the API, so validation still works when the API is down.
- **No test-only code in the processing path.** The API-down demo changes the configured URL instead.
- **No frontend or CSS framework.** One page, plain JavaScript, ~100 lines of CSS. All server data is inserted with `textContent`.

## Assumptions

- The base currency defaults to EUR and can be selected on the invoice form to match the assessment input.
- The supplier invoice number is typed from the supplier's document; the ERP's own document number is the record ID.
- Back-dated invoices are normal and allowed; future dates are rejected (no rate exists yet).
- ECB reference rates are acceptable for conversion.
- "Today" is the server's local date, so a user in Jakarta early in the morning is not rejected.

## Limitations

- No authentication (in production this would sit behind the ERP login and roles).
- No screens to maintain master data; suppliers are seeded.
- No closed accounting periods: any date back to 1999-01-04 is accepted.
- All amounts rounded to 2 decimals, including zero-decimal currencies such as JPY.
- Database created with `EnsureCreated` (no migrations), single user, local only.

## Future extensions (designed, not built)

- **Supplier contract rates:** a contract-rate table checked before calling the API; `RateSource` becomes `Contract`.
- **Manual rate override** with a required reason and audit trail; `RateSource` becomes `Manual`.

Details in [docs/design.md](docs/design.md#future-extensions-designed-not-built).

## Testing and validation

48 automated tests (xUnit), all running against an in-memory SQLite database and a fake HTTP handler, so they never call the internet:

- **Data model:** unique index rejects `INV-1001` vs `inv-1001` for one supplier, allows it for another; timestamps read back as UTC.
- **Frankfurter client:** success, retry after 500, two timeouts, 404 without retry, malformed JSON, missing rate, wrong base, zero rate, rate date after invoice date, currency list.
- **Validation and rounding:** every rule and its edges, lowercase currency, empty currency list, 10.005 → 10.01.
- **Invoice service:** created with exact amounts, same currency without API call, duplicate (one API call only), case-insensitive duplicate, invalid input logged, API down, invalid API response, a concurrent duplicate caught by the unique index, invariant number format on an Indonesian-locale machine, and the rate preview (rate and rate date, same currency, invalid query, API down) storing nothing.

To check that key tests can actually fail, I broke the code on purpose (removed `NOCASE`, disabled the retry, switched to banker's rounding, disabled the unique-index catch) and confirmed the matching tests failed. I also ran every demo case against the real Frankfurter API.

## AI usage

I used Claude (Claude Code) throughout: planning, design, implementation, testing and documentation, and to learn .NET. Every suggestion was reviewed; several were modified or rejected. The full log, with what I accepted, changed, rejected and how I checked it, is in [docs/AI_USAGE.md](docs/AI_USAGE.md).
