using System.Diagnostics;
using System.Globalization;
using InvoicePortal.Data;
using InvoicePortal.Integration;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace InvoicePortal.Invoices;

public enum ProcessOutcome { Created, ValidationFailed, Duplicate, ApiUnavailable, ApiInvalidResponse }

public record ProcessResult(
    ProcessOutcome Outcome,
    SupplierInvoice? Invoice,
    string Message,
    Dictionary<string, string[]>? Errors = null);

/// <summary>Result of a rate preview. Errors is set when the currency or date is invalid.</summary>
public record RatePreview(
    RateOutcome Outcome,
    decimal Rate,
    DateOnly RateDate,
    string Source,
    string BaseCurrency,
    string Message,
    Dictionary<string, string[]>? Errors = null);

/// <summary>
/// The integration flow for one supplier invoice:
/// validate → duplicate check → exchange rate → convert → insert → log.
/// See docs/diagrams/processing-flow.html.
/// </summary>
public class InvoiceService(
    AppDbContext db,
    FrankfurterClient rates,
    IOptions<CompanyOptions> company,
    TimeProvider clock,
    ILogger<InvoiceService> log)
{
    private const string SameCurrencySource = "SameCurrency";
    private const string FrankfurterSource = "Frankfurter/ECB";
    private const int SqliteConstraintError = 19;

    public async Task<ProcessResult> CreateAsync(CreateInvoiceRequest request, CancellationToken ct)
    {
        var timer = Stopwatch.StartNew();
        var selectedBaseCurrency = string.IsNullOrWhiteSpace(request.BaseCurrency)
            ? BaseCurrency
            : request.BaseCurrency.Trim().ToUpperInvariant();
        request = request with { BaseCurrency = selectedBaseCurrency };
        var (number, currency) = InvoiceValidator.Normalize(request);

        var result = await ProcessAsync(request, number, currency, ct);

        await WriteLogAsync(request.SupplierId, number, result, timer.ElapsedMilliseconds, ct);
        return result;
    }

    private async Task<ProcessResult> ProcessAsync(CreateInvoiceRequest request, string number, string currency, CancellationToken ct)
    {
        // 1. Validate input against master data.
        var supplierIds = (await db.Suppliers.Select(s => s.Id).ToListAsync(ct)).ToHashSet();
        var errors = InvoiceValidator.Validate(request, supplierIds, await CurrencyCodesAsync(ct), Today(), request.BaseCurrency);
        if (errors.Count > 0)
            return new ProcessResult(ProcessOutcome.ValidationFailed, null,
                $"Please correct: {string.Join(", ", errors.Keys)}.", errors);

        var amount = request.Amount!.Value;
        var invoiceDate = request.InvoiceDate!.Value;

        // 2. Duplicate pre-check: a friendly answer, and no API call wasted.
        //    (InvoiceNumber uses the NOCASE collation, so this comparison ignores case.)
        var existing = await FindExistingAsync(request.SupplierId, number, ct);
        if (existing is not null)
            return Duplicate(existing, "already exists");

        // 3. Exchange rate.
        var baseCurrency = request.BaseCurrency!;
        var (rateResult, rateSource) = await GetRateAsync(currency, baseCurrency, invoiceDate, ct);
        switch (rateResult.Outcome)
        {
            case RateOutcome.Unavailable:
                return new ProcessResult(ProcessOutcome.ApiUnavailable, null, rateResult.Message);
            case RateOutcome.InvalidResponse:
                return new ProcessResult(ProcessOutcome.ApiInvalidResponse, null, rateResult.Message);
        }
        var (rate, rateDate) = (rateResult.Rate, rateResult.RateDate);

        // 4. Transform into the ERP record.
        var invoice = new SupplierInvoice
        {
            SupplierId = request.SupplierId,
            InvoiceNumber = number,
            InvoiceDate = invoiceDate,
            Currency = currency,
            Amount = amount,
            BaseCurrency = baseCurrency,
            ExchangeRate = rate,
            RateDate = rateDate,
            BaseAmount = Money.ToBaseAmount(amount, rate),
            RateSource = rateSource,
            CreatedAt = clock.GetUtcNow().UtcDateTime,
        };

        // 5. Store. The unique index is the last guard: if another request saved the
        //    same invoice after our pre-check, the database refuses this insert.
        db.SupplierInvoices.Add(invoice);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: SqliteConstraintError })
        {
            db.Entry(invoice).State = EntityState.Detached;
            var winner = await FindExistingAsync(request.SupplierId, number, ct);
            return Duplicate(winner, "was just created by another request");
        }

        // Invariant culture: "912.66", not "912,66", whatever the server's regional settings.
        return new ProcessResult(ProcessOutcome.Created, invoice, string.Create(CultureInfo.InvariantCulture,
            $"Invoice {number} created: {amount:N2} {currency} = {invoice.BaseAmount:N2} {baseCurrency} " +
            $"(rate {rate} from {rateDate:yyyy-MM-dd})."));
    }

    /// <summary>
    /// Rate lookup for the form, before the user submits. Same rules and same API
    /// call as the real flow, but nothing is stored or logged.
    /// </summary>
    public async Task<RatePreview> PreviewRateAsync(string? currency, DateOnly? date, CancellationToken ct, string? baseCurrency = null)
    {
        var selectedBaseCurrency = string.IsNullOrWhiteSpace(baseCurrency)
            ? BaseCurrency
            : baseCurrency.Trim().ToUpperInvariant();
        var errors = InvoiceValidator.ValidateRateQuery(currency, date, await CurrencyCodesAsync(ct), Today(), selectedBaseCurrency);
        if (errors.Count > 0)
            return new RatePreview(RateOutcome.InvalidResponse, 0m, default, "", selectedBaseCurrency, "Invalid rate query.", errors);

        var code = currency!.Trim().ToUpperInvariant();
        var (result, source) = await GetRateAsync(code, selectedBaseCurrency, date!.Value, ct);
        return new RatePreview(result.Outcome, result.Rate, result.RateDate, source, selectedBaseCurrency, result.Message);
    }

    private string BaseCurrency => company.Value.BaseCurrency.ToUpperInvariant();

    private DateOnly Today() => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    private async Task<HashSet<string>> CurrencyCodesAsync(CancellationToken ct)
        => (await db.Currencies.Select(c => c.Code).ToListAsync(ct)).ToHashSet();

    /// <summary>Same currency: rate 1, no API call. Otherwise ask Frankfurter.</summary>
    private async Task<(RateResult Result, string Source)> GetRateAsync(string currency, string baseCurrency, DateOnly date, CancellationToken ct)
        => currency == baseCurrency
            ? (new RateResult(RateOutcome.Ok, 1m, date, "OK"), SameCurrencySource)
            : (await rates.GetRateAsync(currency, baseCurrency, date, ct), FrankfurterSource);

    private Task<SupplierInvoice?> FindExistingAsync(int supplierId, string number, CancellationToken ct)
        => db.SupplierInvoices.AsNoTracking()
            .FirstOrDefaultAsync(i => i.SupplierId == supplierId && i.InvoiceNumber == number, ct);

    private static ProcessResult Duplicate(SupplierInvoice? existing, string reason)
        => new(ProcessOutcome.Duplicate, existing,
            $"Invoice {existing?.InvoiceNumber} from this supplier {reason} (no new record created).");

    private async Task WriteLogAsync(int supplierId, string number, ProcessResult result, long durationMs, CancellationToken ct)
    {
        db.IntegrationLogs.Add(new IntegrationLog
        {
            Timestamp = clock.GetUtcNow().UtcDateTime,
            SupplierId = supplierId > 0 ? supplierId : null,
            InvoiceNumber = number.Length > 0 ? number : null,
            Outcome = result.Outcome.ToString(),
            Message = result.Message,
            DurationMs = durationMs,
            InvoiceId = result.Invoice?.Id,
        });
        await db.SaveChangesAsync(ct);

        log.LogInformation("Invoice {Number} supplier {SupplierId}: {Outcome} in {Ms} ms. {Message}",
            number, supplierId, result.Outcome, durationMs, result.Message);
    }
}
