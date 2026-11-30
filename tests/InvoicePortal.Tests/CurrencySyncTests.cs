using InvoicePortal.Data;
using InvoicePortal.Integration;
using Microsoft.Extensions.Logging.Abstractions;

namespace InvoicePortal.Tests;

public class CurrencySyncTests
{
    private static FrankfurterClient Client(StubHttpHandler stub)
        => new(stub.Client(), NullLogger<FrankfurterClient>.Instance);

    [Fact]
    public async Task Sync_inserts_and_updates_currencies()
    {
        using var t = new TestDb();
        using (var db = t.NewContext())
        {
            db.Currencies.Add(new Currency { Code = "EUR", Name = "Old name" });
            db.SaveChanges();
        }
        var stub = new StubHttpHandler(StubHttpHandler.Json("""{"EUR":"Euro","USD":"United States Dollar"}"""));

        using (var db = t.NewContext())
            await CurrencySync.RunAsync(db, Client(stub), NullLogger.Instance, CancellationToken.None);

        var stored = t.NewContext().Currencies.OrderBy(c => c.Code).ToList();
        Assert.Equal(["EUR", "USD"], stored.Select(c => c.Code));
        Assert.Equal("Euro", stored[0].Name);
    }

    [Fact]
    public async Task Failed_sync_keeps_existing_currencies()
    {
        using var t = new TestDb();
        using (var db = t.NewContext())
        {
            db.Currencies.Add(new Currency { Code = "EUR", Name = "Euro" });
            db.SaveChanges();
        }
        var stub = new StubHttpHandler(StubHttpHandler.Timeout());

        using (var db = t.NewContext())
            await CurrencySync.RunAsync(db, Client(stub), NullLogger.Instance, CancellationToken.None);

        Assert.Equal("EUR", t.NewContext().Currencies.Single().Code);
    }
}
