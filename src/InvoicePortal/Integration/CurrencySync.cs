using InvoicePortal.Data;
using Microsoft.EntityFrameworkCore;

namespace InvoicePortal.Integration;

/// <summary>
/// Copies Frankfurter's currency list into the local Currency table at startup.
/// If the API is down, the existing table stays as it is, so validation keeps working.
/// </summary>
public static class CurrencySync
{
    public static async Task RunAsync(AppDbContext db, FrankfurterClient client, ILogger log, CancellationToken ct)
    {
        var latest = await client.GetCurrenciesAsync(ct);
        if (latest is null || latest.Count == 0)
        {
            var kept = await db.Currencies.CountAsync(ct);
            log.LogWarning("Currency sync failed; keeping {Count} existing currencies", kept);
            return;
        }

        var existing = await db.Currencies.ToDictionaryAsync(c => c.Code, ct);
        foreach (var currency in latest)
        {
            if (existing.TryGetValue(currency.Code, out var row)) row.Name = currency.Name;
            else db.Currencies.Add(currency);
        }
        await db.SaveChangesAsync(ct);
        log.LogInformation("Currency sync: {Count} currencies from Frankfurter", latest.Count);
    }
}
