# Supplier Invoice Portal Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A local web portal that takes a supplier invoice, gets the exchange rate for the invoice date from Frankfurter, converts it to the company base currency, and stores it as a fictional ERP record, with clear handling of bad input, API failure and duplicates.

**Architecture:** One ASP.NET Core Minimal API project serving JSON endpoints and a static HTML page. An `InvoiceService` runs validate, duplicate check, rate lookup, convert, insert, log. A `FrankfurterClient` wraps the public API with timeout, one retry and response validation. EF Core stores everything in a local SQLite file.

**Tech Stack:** .NET 10 (SDK 10.0.404), ASP.NET Core Minimal API, EF Core SQLite, xUnit, plain HTML/JS/CSS.

**Spec:** `docs/design.md`

## Global Constraints

- Scope budget: up to 8 hours total. Submit by Thu 3 Dec 2026, 19:15 WIB. Checkpoint Tue night: if success, failure and duplicate don't all work end to end, stop and reassess.
- No frontend framework, no CSS library (Pico.css rejected: archived, v2.1.1 final).
- Money is `decimal` everywhere. `BaseAmount = Math.Round(Amount * Rate, 2, MidpointRounding.AwayFromZero)`.
- Base currency comes from `Company:BaseCurrency` in `appsettings.json`, default `EUR`.
- Frankfurter base URL `https://api.frankfurter.dev/v1/` from `Frankfurter:BaseUrl`; timeout `Frankfurter:TimeoutSeconds` = 5; exactly one retry on network error, timeout or 5xx; no retry on 4xx.
- Duplicate rule: unique (SupplierId, InvoiceNumber), InvoiceNumber compared case-insensitively (SQLite `NOCASE` collation).
- Valid invoice date: 1999-01-04 to today inclusive. "Today" is the machine's local date (`TimeProvider.GetLocalNow()`), so a Jakarta user at 06:00 WIB is not rejected.
- Invoice number: trimmed, required, max 50 characters. Currency: trimmed, uppercased, must exist in the Currency table. Amount: > 0, max 2 decimals, max 999,999,999.99.
- Outcome names, used in logs and responses: `Created`, `ValidationFailed`, `Duplicate`, `ApiUnavailable`, `ApiInvalidResponse`. HTTP: 201, 400, 409, 503, 502.
- Every commit message ends with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- Kevin writes `docs/AI_USAGE.md` entries as work happens (asked, accepted, modified, rejected, how validated). It is not reconstructed at the end.

## Review Focus

1. Whitespace-only invoice number `"   "` must be rejected as missing, not stored as blank. Test in Task 3.
2. Lowercase currency `"usd"` must be accepted as `USD`. Test in Task 3.
3. A huge amount must be rejected by validation before `Amount * Rate` can overflow. Test in Task 3.
4. Frankfurter 404 (currency unsupported on that date) must return `ApiInvalidResponse` (502) with no retry, not `ApiUnavailable`. Test in Task 2.
5. Startup currency sync failed and the Currency table is empty: validation must say the currency list is unavailable, not "unknown currency". Test in Task 3.

---

### Task 1: Solution, data model and the unique index

**Files:**
- Create: `.gitignore` (`bin/`, `obj/`, `*.db`, `.vs/`)
- Create: `InvoicePortal.slnx`, `src/InvoicePortal/InvoicePortal.csproj`, `tests/InvoicePortal.Tests/InvoicePortal.Tests.csproj`
- Create: `src/InvoicePortal/Data/Entities.cs`, `src/InvoicePortal/Data/AppDbContext.cs`, `src/InvoicePortal/Data/SeedData.cs`
- Create: `docs/AI_USAGE.md` (headings only: Planning, Build, Testing, Docs; each entry: what I asked, what AI suggested, accepted / modified / rejected, how I checked)
- Test: `tests/InvoicePortal.Tests/DataModelTests.cs`, `tests/InvoicePortal.Tests/TestDb.cs`

**Interfaces:**
- Produces:
  - `Supplier { int Id; string Code; string Name; }`
  - `Currency { string Code /*PK*/; string Name; }`
  - `SupplierInvoice { int Id; int SupplierId; Supplier? Supplier; string InvoiceNumber; DateOnly InvoiceDate; string Currency; decimal Amount; string BaseCurrency; decimal ExchangeRate; DateOnly RateDate; decimal BaseAmount; string RateSource; DateTime CreatedAt; }`
  - `IntegrationLog { int Id; DateTime Timestamp; int? SupplierId; string? InvoiceNumber; string Outcome; string Message; long DurationMs; int? InvoiceId; }`
  - `AppDbContext(DbContextOptions<AppDbContext>)` with `Suppliers`, `Currencies`, `SupplierInvoices`, `IntegrationLogs`
  - `static void SeedData.Apply(AppDbContext db)`: inserts suppliers `SUP-001 Acme Office Supplies`, `SUP-002 Nordic Paper AB`, `SUP-003 Tokyo Parts KK`, `SUP-004 Jakarta Logistics PT` only when the table is empty
  - `sealed class TestDb : IDisposable` (test helper): opens one SQLite in-memory connection, exposes `DbContextOptions<AppDbContext> Options`, runs `EnsureCreated()` + `SeedData.Apply` once, and `AppDbContext NewContext()` returns a fresh context on the same connection (Task 4 uses two contexts to simulate a concurrent submit)

- [ ] **Step 1: Scaffold**

Run in `D:\Project\unit4-invoice-portal`:
```bash
git init
dotnet new sln -n InvoicePortal
dotnet new web -o src/InvoicePortal
dotnet new xunit -o tests/InvoicePortal.Tests
dotnet sln add src/InvoicePortal tests/InvoicePortal.Tests
dotnet add src/InvoicePortal package Microsoft.EntityFrameworkCore.Sqlite
dotnet add tests/InvoicePortal.Tests reference src/InvoicePortal
```
Expected: `dotnet build` succeeds.

- [ ] **Step 2: Write the failing tests** in `DataModelTests.cs`

```csharp
[Fact] public void Seed_inserts_four_suppliers()
{
    using var t = new TestDb();
    Assert.Equal(4, t.NewContext().Suppliers.Count());
}

[Fact] public void Unique_index_rejects_same_supplier_and_invoice_number_ignoring_case()
{
    using var t = new TestDb();
    using var db = t.NewContext();
    db.SupplierInvoices.Add(NewInvoice(supplierId: 1, number: "INV-1001"));
    db.SaveChanges();
    db.SupplierInvoices.Add(NewInvoice(supplierId: 1, number: "inv-1001"));
    Assert.Throws<DbUpdateException>(() => db.SaveChanges());
}

[Fact] public void Same_invoice_number_for_another_supplier_is_allowed() { /* supplier 1 and 2, both "INV-1001", SaveChanges succeeds */ }
```
`NewInvoice` is a private helper filling every required field with fixed values.

- [ ] **Step 3: Run to verify they fail**

Run: `dotnet test`
Expected: compile errors (types not defined).

- [ ] **Step 4: Implement the entities, `AppDbContext` and `SeedData`**

In `OnModelCreating`: `HasIndex(i => new { i.SupplierId, i.InvoiceNumber }).IsUnique()`; `Property(i => i.InvoiceNumber).UseCollation("NOCASE").HasMaxLength(50)`; `Currency.Code` max length 3; FK `SupplierInvoice.SupplierId → Supplier.Id`.

- [ ] **Step 5: Run to verify they pass**

Run: `dotnet test`
Expected: 3 passed.

- [ ] **Step 6: Commit**

```bash
git add -A
git commit -m "feat: solution, data model, unique invoice index"
```

---

### Task 2: Frankfurter client

**Files:**
- Create: `src/InvoicePortal/Integration/FrankfurterClient.cs`
- Test: `tests/InvoicePortal.Tests/FrankfurterClientTests.cs`, `tests/InvoicePortal.Tests/StubHttpHandler.cs`

**Interfaces:**
- Produces:
  - `enum RateOutcome { Ok, Unavailable, InvalidResponse }`
  - `record RateResult(RateOutcome Outcome, decimal Rate, DateOnly RateDate, string Message)`
  - `class FrankfurterClient(HttpClient http, ILogger<FrankfurterClient> log)`
    - `Task<RateResult> GetRateAsync(string from, string to, DateOnly date, CancellationToken ct)`: `GET {date:yyyy-MM-dd}?base={from}&symbols={to}`
    - `Task<IReadOnlyList<Currency>?> GetCurrenciesAsync(CancellationToken ct)`: `GET currencies`, returns `null` on any failure
  - Test helper `StubHttpHandler(params Func<HttpRequestMessage, HttpResponseMessage>[] responses)` with `int Calls`; a response func may `throw new TaskCanceledException()` to simulate a timeout.

- [ ] **Step 1: Write the failing tests**

Requests are for `GetRateAsync("USD", "EUR", new DateOnly(2026, 11, 28), ct)` unless noted.
- `Ok_returns_rate_and_rate_date`: body `{"amount":1.0,"base":"USD","date":"2026-11-27","rates":{"EUR":0.91266}}` → `Ok`, `0.91266m`, `2026-11-27`.
- `Retries_once_after_500_then_succeeds`: 500 then the OK body → `Ok`, `Calls == 2`.
- `Timeout_twice_returns_unavailable`: two `TaskCanceledException` → `Unavailable`, `Calls == 2`.
- `Not_found_returns_invalid_without_retry`: 404 → `InvalidResponse`, `Calls == 1`. (Review Focus 4)
- `Malformed_json_returns_invalid`: body `not json` → `InvalidResponse`.
- `Missing_rate_returns_invalid`: rates `{}` → `InvalidResponse`.
- `Base_mismatch_returns_invalid`: base `"GBP"` → `InvalidResponse`.
- `Zero_rate_returns_invalid`: `"EUR":0` → `InvalidResponse`.
- `Rate_date_after_invoice_date_returns_invalid`: date `"2026-11-30"` → `InvalidResponse`.

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test --filter FrankfurterClientTests`
Expected: compile errors.

- [ ] **Step 3: Implement `FrankfurterClient`**

Loop of at most 2 attempts with 300 ms between; retry only on `HttpRequestException`, `TaskCanceledException` and status ≥ 500. Deserialize with `JsonSerializerDefaults.Web` into a private `record FrankfurterResponse(decimal Amount, string Base, DateOnly Date, Dictionary<string, decimal> Rates)`. Log each attempt's outcome with `ILogger`. Messages are user-facing, e.g. `"Exchange rate service is unavailable. Please try again later."`.

- [ ] **Step 4: Run to verify they pass**

Run: `dotnet test --filter FrankfurterClientTests`
Expected: 9 passed.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "feat: Frankfurter client with timeout, retry and response validation"
```

---

### Task 3: Validation and money rounding

**Files:**
- Create: `src/InvoicePortal/Invoices/CreateInvoiceRequest.cs`, `src/InvoicePortal/Invoices/InvoiceValidator.cs`, `src/InvoicePortal/Invoices/Money.cs`
- Test: `tests/InvoicePortal.Tests/InvoiceValidatorTests.cs`, `tests/InvoicePortal.Tests/MoneyTests.cs`

**Interfaces:**
- Produces:
  - `record CreateInvoiceRequest(int SupplierId, string? InvoiceNumber, string? Currency, decimal? Amount, DateOnly? InvoiceDate)`
  - `static Dictionary<string, string[]> InvoiceValidator.Validate(CreateInvoiceRequest r, IReadOnlySet<int> supplierIds, IReadOnlySet<string> currencyCodes, DateOnly today)`: empty dictionary = valid; keys are camelCase field names (`supplierId`, `invoiceNumber`, `currency`, `amount`, `invoiceDate`)
  - `static (string InvoiceNumber, string Currency) InvoiceValidator.Normalize(CreateInvoiceRequest r)`: trimmed number, trimmed uppercase currency
  - `static decimal Money.ToBaseAmount(decimal amount, decimal rate)`
  - `static readonly DateOnly InvoiceValidator.EarliestDate = new(1999, 1, 4)`

- [ ] **Step 1: Write the failing tests**

Valid baseline: supplier 1, `"INV-1001"`, `"USD"`, `1000m`, `2026-11-28`; today `2026-11-30`; currencies `{EUR, USD, JPY}`.
- `Valid_request_has_no_errors`.
- One test per rule, each asserting only its key: unknown supplier `99`; number `null`; number `"   "` (Review Focus 1); number of 51 chars; currency `"XXX"`; amount `0`; amount `-5`; amount `10.005m`; amount `1_000_000_000m` (Review Focus 3); date `null`; date `2026-12-01` (future); date `1999-01-03`.
- `Lowercase_currency_is_valid`: `" usd "` → no errors, and `Normalize` gives `"USD"` (Review Focus 2).
- `Empty_currency_list_reports_list_unavailable`: currencies `{}` → `errors["currency"]` contains `"Currency list is not available. Please try again later."` (Review Focus 5)
- `MoneyTests`: `ToBaseAmount(1000m, 0.91266m) == 912.66m`; `ToBaseAmount(1m, 10.005m) == 10.01m` (away from zero, not banker's 10.00).

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test --filter "InvoiceValidatorTests|MoneyTests"`
Expected: compile errors.

- [ ] **Step 3: Implement `InvoiceValidator`, `Normalize` and `Money.ToBaseAmount`**

- [ ] **Step 4: Run to verify they pass**

Run: `dotnet test --filter "InvoiceValidatorTests|MoneyTests"`
Expected: all passed.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "feat: invoice validation and decimal rounding"
```

---

### Task 4: Invoice service (the processing flow)

**Files:**
- Create: `src/InvoicePortal/Invoices/InvoiceService.cs`, `src/InvoicePortal/CompanyOptions.cs`
- Test: `tests/InvoicePortal.Tests/InvoiceServiceTests.cs`, `tests/InvoicePortal.Tests/FixedTimeProvider.cs`

**Interfaces:**
- Consumes: `AppDbContext`, `FrankfurterClient`, `InvoiceValidator`, `Money` (Tasks 1-3)
- Produces:
  - `class CompanyOptions { public string BaseCurrency { get; set; } = "EUR"; }`
  - `enum ProcessOutcome { Created, ValidationFailed, Duplicate, ApiUnavailable, ApiInvalidResponse }`
  - `record ProcessResult(ProcessOutcome Outcome, SupplierInvoice? Invoice, string Message, Dictionary<string, string[]>? Errors)`
  - `class InvoiceService(AppDbContext db, FrankfurterClient rates, IOptions<CompanyOptions> company, TimeProvider clock, ILogger<InvoiceService> log)`
    - `Task<ProcessResult> CreateAsync(CreateInvoiceRequest request, CancellationToken ct)`
  - Test helper `FixedTimeProvider(DateTimeOffset now) : TimeProvider` overriding `GetUtcNow` and `LocalTimeZone` (UTC)

- [ ] **Step 1: Write the failing tests** (TestDb + StubHttpHandler, today 2026-11-30)

- `Creates_invoice_with_converted_amount`: USD 1000 on 2026-11-28, stub rate 0.91266 dated 2026-11-27 → `Created`; stored `BaseAmount 912.66`, `RateDate 2026-11-27`, `RateSource "Frankfurter/ECB"`, `BaseCurrency "EUR"`; one log row `Created` with `InvoiceId` set.
- `Same_currency_skips_api`: EUR invoice → `Created`, rate `1`, `RateSource "SameCurrency"`, `stub.Calls == 0`.
- `Second_submit_is_duplicate_and_calls_api_once`: submit twice → second is `Duplicate`, returns the existing invoice, `stub.Calls == 1`, 1 invoice row, 2 log rows.
- `Duplicate_check_ignores_case`: `"INV-1001"` then `"inv-1001"` → `Duplicate`.
- `Invalid_input_is_logged_and_not_stored`: amount 0 → `ValidationFailed`, `Errors` has `amount`, 0 invoices, 1 log row.
- `Api_down_returns_unavailable_and_stores_nothing`: two timeouts → `ApiUnavailable`, 0 invoices, log row `ApiUnavailable`.
- `Invalid_api_response_returns_invalid`: rates `{}` → `ApiInvalidResponse`.
- `Concurrent_duplicate_is_caught_by_unique_index`: the stub's response func first inserts the same invoice through a second context from `TestDb.NewContext()` (another submit finishing during our API call), then returns the OK body → `Duplicate`, 1 invoice row.

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test --filter InvoiceServiceTests`
Expected: compile errors.

- [ ] **Step 3: Implement `CreateAsync`**

Order, exactly as `docs/design.md` § Processing flow: normalize, validate (supplier ids and currency codes loaded from the DB), duplicate pre-check, rate (same currency → 1), convert, insert, catch `DbUpdateException` whose inner `SqliteException.SqliteErrorCode == 19` → `Duplicate`. Measure duration with `Stopwatch`; write one `IntegrationLog` row and one `ILogger` line per call, whatever the outcome.

- [ ] **Step 4: Run to verify they pass**

Run: `dotnet test`
Expected: all tests pass.

- [ ] **Step 5: Commit**

```bash
git add -A
git commit -m "feat: invoice processing flow with duplicate guard and logging"
```

---

### Task 5: Endpoints, startup and the request file

**Files:**
- Modify: `src/InvoicePortal/Program.cs`
- Modify: `src/InvoicePortal/appsettings.json`
- Create: `src/InvoicePortal/Integration/CurrencySync.cs`
- Create: `src/InvoicePortal/requests.http`

**Interfaces:**
- Consumes: everything from Tasks 1-4
- Produces (HTTP, used by Task 6):
  - `POST /api/invoices` body `CreateInvoiceRequest` → 201 invoice / 400 `ValidationProblem` (errors dictionary) / 409 `{ message, invoice }` / 503 `{ message }` / 502 `{ message }`
  - `GET /api/invoices` → latest first, each with `supplierName`
  - `GET /api/logs` → latest 50
  - `GET /api/suppliers`, `GET /api/currencies`, `GET /api/config` → `{ baseCurrency }`
  - `static Task CurrencySync.RunAsync(AppDbContext db, FrankfurterClient client, ILogger log, CancellationToken ct)`: upsert on success, log a warning and keep the table on failure

- [ ] **Step 1: Wire up `Program.cs`**

`AddDbContext<AppDbContext>` with `Data Source=invoices.db`; `AddHttpClient<FrankfurterClient>` with `BaseAddress` and `Timeout` from config; `Configure<CompanyOptions>(Company section)`; `AddSingleton(TimeProvider.System)`; `AddScoped<InvoiceService>`. At startup in a scope: `EnsureCreated`, `SeedData.Apply`, `CurrencySync.RunAsync`. `UseDefaultFiles` + `UseStaticFiles`. Map the endpoints above; map `ProcessOutcome` to status codes in one `switch`.

`appsettings.json` adds:
```json
"Company": { "BaseCurrency": "EUR" },
"Frankfurter": { "BaseUrl": "https://api.frankfurter.dev/v1/", "TimeoutSeconds": 5 }
```

- [ ] **Step 2: Write `requests.http`**

One request each: success (USD 1000, 2026-11-28), same request again (duplicate), invalid (amount 0, currency `XXX`), plus the GET endpoints.

- [ ] **Step 3: Verify by hand**

Run: `dotnet run --project src/InvoicePortal`, then the requests in `requests.http` (or curl).
Expected: 201, then 409, then 400 with `amount` and `currency` errors; `GET /api/logs` shows all three.

Run: `dotnet run --project src/InvoicePortal --Frankfurter:BaseUrl=http://localhost:9/` and POST a USD invoice with a new number.
Expected: 503 with the unavailable message, after about one retry; a startup warning that the currency sync failed.

- [ ] **Step 4: Commit**

```bash
git add -A
git commit -m "feat: API endpoints, currency sync at startup, request file"
```

**Checkpoint (Tue night):** success, failure and duplicate all work through the API. If not, stop and reassess before Task 6.

---

### Task 6: The portal page

**Files:**
- Create: `src/InvoicePortal/wwwroot/index.html`, `src/InvoicePortal/wwwroot/app.js`, `src/InvoicePortal/wwwroot/styles.css`

**Interfaces:**
- Consumes: the HTTP endpoints from Task 5

- [ ] **Step 1: Build the page**

- Form: supplier `<select>` (from `/api/suppliers`), invoice number, currency `<select>` (from `/api/currencies`), amount (`type="number" step="0.01"`), invoice date (`type="date"`, `max` = today). Base currency shown read-only from `/api/config`.
- Result panel: green on 201 (invoice number, rate, rate date, base amount); red on 400 (each field error next to its field), 409 (message + existing invoice), 502/503 (message). Network failure to our own API shows "Portal API is not reachable."
- Two tables, refreshed after every submit: saved invoices, processing log.
- Own CSS only: system font stack, one-column form, table borders, green/red status colours.
- All values inserted with `textContent`, never `innerHTML`.

- [ ] **Step 2: Verify in the browser**

Run: `dotnet run --project src/InvoicePortal`, open the printed URL.
Expected: success shows green with base amount 912.66 for USD 1000 on 2026-11-28 (if the rate is unchanged); resubmit shows 409; amount 0 shows the field error; both tables update.

- [ ] **Step 3: Commit**

```bash
git add -A
git commit -m "feat: portal page"
```

---

### Task 7: Documentation, AI log and demo run

**Files:**
- Create: `README.md`
- Modify: `docs/AI_USAGE.md`, `docs/design.md` (only if the build changed a decision)

- [ ] **Step 1: Write `README.md`**

Sections: what it does (2 lines), prerequisites (.NET 10 SDK), run (`dotnet run --project src/InvoicePortal`), test (`dotnet test`), demo script (success, duplicate, invalid input, API down with the `--Frankfurter:BaseUrl` override), architecture summary with links to the three diagrams, key decisions, assumptions, limitations, future extensions (link to design.md), AI usage summary (link to AI_USAGE.md), testing summary.

- [ ] **Step 2: Complete `docs/AI_USAGE.md`**

Kevin's own entries. Include at least: Pico.css suggestion rejected (archived); Frankfurter weekend behaviour checked by calling the API (28 Nov → 27 Nov rate); any generated code changed after review, and why; how tests were used to check AI output.

- [ ] **Step 3: Full demo rehearsal from a clean clone**

Run: delete `invoices.db`, `dotnet test`, `dotnet run --project src/InvoicePortal`, walk the four demo cases in the page.
Expected: all tests pass; all four cases behave as in the README; total demo under 20 minutes.

- [ ] **Step 4: Commit and package**

```bash
git add -A
git commit -m "docs: README, AI usage log, demo script"
```
Then push to the repo (or zip), as agreed with the recruiter. Submit by Wed night; hard deadline Thu 3 Dec 19:15 WIB.
