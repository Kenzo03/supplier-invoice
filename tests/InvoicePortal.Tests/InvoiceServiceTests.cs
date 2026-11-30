using InvoicePortal.Data;
using InvoicePortal.Integration;
using InvoicePortal.Invoices;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace InvoicePortal.Tests;

public class InvoiceServiceTests : IDisposable
{
    private const string OkBody =
        """{"amount":1.0,"base":"USD","date":"2026-11-27","rates":{"EUR":0.91266}}""";

    private static readonly CreateInvoiceRequest UsdInvoice =
        new(SupplierId: 1, InvoiceNumber: "INV-1001", Currency: "USD", Amount: 1000m, InvoiceDate: new DateOnly(2026, 11, 28));

    private readonly TestDb _t = new();

    public InvoiceServiceTests()
    {
        using var db = _t.NewContext();
        db.Currencies.AddRange(
            new Currency { Code = "EUR", Name = "Euro" },
            new Currency { Code = "USD", Name = "United States Dollar" });
        db.SaveChanges();
    }

    public void Dispose() => _t.Dispose();

    private InvoiceService Service(StubHttpHandler stub) => new(
        _t.NewContext(),
        new FrankfurterClient(stub.Client(), NullLogger<FrankfurterClient>.Instance),
        Options.Create(new CompanyOptions()),
        new FixedTimeProvider(new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.Zero)),
        NullLogger<InvoiceService>.Instance);

    private Task<ProcessResult> Submit(StubHttpHandler stub, CreateInvoiceRequest request)
        => Service(stub).CreateAsync(request, CancellationToken.None);

    private AppDbContext Read() => _t.NewContext();

    // --- Rate preview (shown in the form before submitting) ---------------

    [Fact]
    public async Task Preview_returns_rate_and_rate_date_without_storing_anything()
    {
        var stub = new StubHttpHandler(StubHttpHandler.Json(OkBody));

        var preview = await Service(stub).PreviewRateAsync(" usd ", new DateOnly(2026, 11, 28), CancellationToken.None);

        Assert.Null(preview.Errors);
        Assert.Equal(RateOutcome.Ok, preview.Outcome);
        Assert.Equal(0.91266m, preview.Rate);
        Assert.Equal(new DateOnly(2026, 11, 27), preview.RateDate);
        Assert.Equal("Frankfurter/ECB", preview.Source);
        Assert.Equal("EUR", preview.BaseCurrency);
        Assert.Empty(Read().SupplierInvoices);
        Assert.Empty(Read().IntegrationLogs);
    }

    [Fact]
    public async Task Preview_same_currency_is_one_without_api_call()
    {
        var stub = new StubHttpHandler(StubHttpHandler.Json(OkBody));

        var preview = await Service(stub).PreviewRateAsync("EUR", new DateOnly(2026, 11, 28), CancellationToken.None);

        Assert.Equal(1m, preview.Rate);
        Assert.Equal("SameCurrency", preview.Source);
        Assert.Equal(0, stub.Calls);
    }

    [Fact]
    public async Task Preview_rejects_unknown_currency_and_future_date_without_api_call()
    {
        var stub = new StubHttpHandler(StubHttpHandler.Json(OkBody));

        var preview = await Service(stub).PreviewRateAsync("XXX", new DateOnly(2026, 12, 1), CancellationToken.None);

        Assert.Equal(["currency", "invoiceDate"], preview.Errors!.Keys.Order());
        Assert.Equal(0, stub.Calls);
    }

    [Fact]
    public async Task Preview_api_down_returns_unavailable()
    {
        var stub = new StubHttpHandler(StubHttpHandler.Timeout(), StubHttpHandler.Timeout());

        var preview = await Service(stub).PreviewRateAsync("USD", new DateOnly(2026, 11, 28), CancellationToken.None);

        Assert.Equal(RateOutcome.Unavailable, preview.Outcome);
    }

    [Fact]
    public async Task Creates_invoice_with_converted_amount()
    {
        var result = await Submit(new StubHttpHandler(StubHttpHandler.Json(OkBody)), UsdInvoice);

        Assert.Equal(ProcessOutcome.Created, result.Outcome);
        var stored = Read().SupplierInvoices.Single();
        Assert.Equal(912.66m, stored.BaseAmount);
        Assert.Equal(0.91266m, stored.ExchangeRate);
        Assert.Equal(new DateOnly(2026, 11, 27), stored.RateDate);
        Assert.Equal("Frankfurter/ECB", stored.RateSource);
        Assert.Equal("EUR", stored.BaseCurrency);
        var log = Read().IntegrationLogs.Single();
        Assert.Equal("Created", log.Outcome);
        Assert.Equal(stored.Id, log.InvoiceId);
    }

    [Fact]
    public async Task Created_message_uses_invariant_number_format()
    {
        // The demo PC runs an Indonesian locale, where 912.66 would print as "912,66".
        var previous = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("id-ID");
        try
        {
            var result = await Submit(new StubHttpHandler(StubHttpHandler.Json(OkBody)), UsdInvoice);

            Assert.Contains("1,000.00 USD = 912.66 EUR (rate 0.91266 from 2026-11-27)", result.Message);
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    [Fact]
    public async Task Same_currency_skips_api()
    {
        var stub = new StubHttpHandler(StubHttpHandler.Json(OkBody));

        var result = await Submit(stub, UsdInvoice with { Currency = "EUR" });

        Assert.Equal(ProcessOutcome.Created, result.Outcome);
        Assert.Equal(0, stub.Calls);
        var stored = Read().SupplierInvoices.Single();
        Assert.Equal(1m, stored.ExchangeRate);
        Assert.Equal(1000m, stored.BaseAmount);
        Assert.Equal("SameCurrency", stored.RateSource);
    }

    [Fact]
    public async Task Second_submit_is_duplicate_and_calls_api_once()
    {
        var stub = new StubHttpHandler(StubHttpHandler.Json(OkBody));
        var first = await Submit(stub, UsdInvoice);

        var second = await Submit(stub, UsdInvoice);

        Assert.Equal(ProcessOutcome.Duplicate, second.Outcome);
        Assert.Equal(first.Invoice!.Id, second.Invoice!.Id);
        Assert.Equal(1, stub.Calls);
        Assert.Equal(1, Read().SupplierInvoices.Count());
        Assert.Equal(2, Read().IntegrationLogs.Count());
    }

    [Fact]
    public async Task Duplicate_check_ignores_case()
    {
        var stub = new StubHttpHandler(StubHttpHandler.Json(OkBody));
        await Submit(stub, UsdInvoice);

        var second = await Submit(stub, UsdInvoice with { InvoiceNumber = "inv-1001" });

        Assert.Equal(ProcessOutcome.Duplicate, second.Outcome);
    }

    [Fact]
    public async Task Invalid_input_is_logged_and_not_stored()
    {
        var result = await Submit(new StubHttpHandler(StubHttpHandler.Json(OkBody)), UsdInvoice with { Amount = 0m });

        Assert.Equal(ProcessOutcome.ValidationFailed, result.Outcome);
        Assert.True(result.Errors!.ContainsKey("amount"));
        Assert.Empty(Read().SupplierInvoices);
        Assert.Equal("ValidationFailed", Read().IntegrationLogs.Single().Outcome);
    }

    [Fact]
    public async Task Api_down_returns_unavailable_and_stores_nothing()
    {
        var stub = new StubHttpHandler(StubHttpHandler.Timeout(), StubHttpHandler.Timeout());

        var result = await Submit(stub, UsdInvoice);

        Assert.Equal(ProcessOutcome.ApiUnavailable, result.Outcome);
        Assert.Empty(Read().SupplierInvoices);
        Assert.Equal("ApiUnavailable", Read().IntegrationLogs.Single().Outcome);
    }

    [Fact]
    public async Task Invalid_api_response_returns_invalid()
    {
        var body = """{"amount":1.0,"base":"USD","date":"2026-11-27","rates":{}}""";

        var result = await Submit(new StubHttpHandler(StubHttpHandler.Json(body)), UsdInvoice);

        Assert.Equal(ProcessOutcome.ApiInvalidResponse, result.Outcome);
        Assert.Empty(Read().SupplierInvoices);
    }

    [Fact]
    public async Task Concurrent_duplicate_is_caught_by_unique_index()
    {
        // While our request waits for the exchange rate, another request saves the
        // same invoice. Our duplicate pre-check already passed, so only the unique
        // index can stop the second insert.
        var ok = StubHttpHandler.Json(OkBody);
        var stub = new StubHttpHandler(req =>
        {
            using var other = _t.NewContext();
            other.SupplierInvoices.Add(new SupplierInvoice
            {
                SupplierId = 1, InvoiceNumber = "INV-1001", InvoiceDate = new DateOnly(2026, 11, 28),
                Currency = "USD", Amount = 1000m, BaseCurrency = "EUR", ExchangeRate = 0.91266m,
                RateDate = new DateOnly(2026, 11, 27), BaseAmount = 912.66m, RateSource = "Frankfurter/ECB",
                CreatedAt = new DateTime(2026, 11, 30, 8, 59, 0, DateTimeKind.Utc),
            });
            other.SaveChanges();
            return ok(req);
        });

        var result = await Submit(stub, UsdInvoice);

        Assert.Equal(ProcessOutcome.Duplicate, result.Outcome);
        Assert.Equal(1, Read().SupplierInvoices.Count());
        Assert.Equal("Duplicate", Read().IntegrationLogs.Single().Outcome);
    }
}
