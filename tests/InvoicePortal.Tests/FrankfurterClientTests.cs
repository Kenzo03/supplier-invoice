using System.Net;
using InvoicePortal.Integration;
using Microsoft.Extensions.Logging.Abstractions;

namespace InvoicePortal.Tests;

public class FrankfurterClientTests
{
    private static readonly DateOnly Saturday = new(2026, 11, 28);

    private const string OkBody =
        """{"amount":1.0,"base":"USD","date":"2026-11-27","rates":{"EUR":0.91266}}""";

    private static FrankfurterClient ClientFor(StubHttpHandler stub)
        => new(stub.Client(), NullLogger<FrankfurterClient>.Instance);

    private static Task<RateResult> GetUsdEur(StubHttpHandler stub)
        => ClientFor(stub).GetRateAsync("USD", "EUR", Saturday, CancellationToken.None);

    [Fact]
    public async Task Ok_returns_rate_and_rate_date()
    {
        var stub = new StubHttpHandler(StubHttpHandler.Json(OkBody));

        var result = await GetUsdEur(stub);

        Assert.Equal(RateOutcome.Ok, result.Outcome);
        Assert.Equal(0.91266m, result.Rate);
        Assert.Equal(new DateOnly(2026, 11, 27), result.RateDate);
        Assert.Equal("http://frankfurter.test/v1/2026-11-28?base=USD&symbols=EUR", stub.Urls.Single());
    }

    [Fact]
    public async Task Retries_once_after_500_then_succeeds()
    {
        var stub = new StubHttpHandler(
            StubHttpHandler.Status(HttpStatusCode.InternalServerError),
            StubHttpHandler.Json(OkBody));

        var result = await GetUsdEur(stub);

        Assert.Equal(RateOutcome.Ok, result.Outcome);
        Assert.Equal(2, stub.Calls);
    }

    [Fact]
    public async Task Timeout_twice_returns_unavailable()
    {
        var stub = new StubHttpHandler(StubHttpHandler.Timeout(), StubHttpHandler.Timeout());

        var result = await GetUsdEur(stub);

        Assert.Equal(RateOutcome.Unavailable, result.Outcome);
        Assert.Equal(2, stub.Calls);
    }

    [Fact]
    public async Task Not_found_returns_invalid_without_retry()
    {
        var stub = new StubHttpHandler(StubHttpHandler.Json("""{"message":"not found"}""", HttpStatusCode.NotFound));

        var result = await GetUsdEur(stub);

        Assert.Equal(RateOutcome.InvalidResponse, result.Outcome);
        Assert.Equal(1, stub.Calls);
    }

    [Fact]
    public async Task Malformed_json_returns_invalid()
    {
        var result = await GetUsdEur(new StubHttpHandler(StubHttpHandler.Json("not json")));

        Assert.Equal(RateOutcome.InvalidResponse, result.Outcome);
    }

    [Fact]
    public async Task Missing_rate_returns_invalid()
    {
        var body = """{"amount":1.0,"base":"USD","date":"2026-11-27","rates":{}}""";

        var result = await GetUsdEur(new StubHttpHandler(StubHttpHandler.Json(body)));

        Assert.Equal(RateOutcome.InvalidResponse, result.Outcome);
    }

    [Fact]
    public async Task Base_mismatch_returns_invalid()
    {
        var body = """{"amount":1.0,"base":"GBP","date":"2026-11-27","rates":{"EUR":0.91266}}""";

        var result = await GetUsdEur(new StubHttpHandler(StubHttpHandler.Json(body)));

        Assert.Equal(RateOutcome.InvalidResponse, result.Outcome);
    }

    [Fact]
    public async Task Zero_rate_returns_invalid()
    {
        var body = """{"amount":1.0,"base":"USD","date":"2026-11-27","rates":{"EUR":0}}""";

        var result = await GetUsdEur(new StubHttpHandler(StubHttpHandler.Json(body)));

        Assert.Equal(RateOutcome.InvalidResponse, result.Outcome);
    }

    [Fact]
    public async Task Rate_date_after_invoice_date_returns_invalid()
    {
        var body = """{"amount":1.0,"base":"USD","date":"2026-11-30","rates":{"EUR":0.91266}}""";

        var result = await GetUsdEur(new StubHttpHandler(StubHttpHandler.Json(body)));

        Assert.Equal(RateOutcome.InvalidResponse, result.Outcome);
    }

    [Fact]
    public async Task Currencies_are_returned_as_list()
    {
        var stub = new StubHttpHandler(StubHttpHandler.Json("""{"EUR":"Euro","USD":"United States Dollar"}"""));

        var list = await ClientFor(stub).GetCurrenciesAsync(CancellationToken.None);

        Assert.NotNull(list);
        Assert.Equal(["EUR", "USD"], list.Select(c => c.Code).Order());
        Assert.Equal("http://frankfurter.test/v1/currencies", stub.Urls.Single());
    }

    [Fact]
    public async Task Currencies_failure_returns_null()
    {
        var stub = new StubHttpHandler(StubHttpHandler.Timeout());

        Assert.Null(await ClientFor(stub).GetCurrenciesAsync(CancellationToken.None));
    }
}
