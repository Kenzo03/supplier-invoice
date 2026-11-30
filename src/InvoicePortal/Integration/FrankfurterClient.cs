using System.Globalization;
using System.Text.Json;
using InvoicePortal.Data;

namespace InvoicePortal.Integration;

public enum RateOutcome { Ok, Unavailable, InvalidResponse }

public record RateResult(RateOutcome Outcome, decimal Rate, DateOnly RateDate, string Message)
{
    public static RateResult Unavailable(string message) => new(RateOutcome.Unavailable, 0m, default, message);
    public static RateResult Invalid(string message) => new(RateOutcome.InvalidResponse, 0m, default, message);
}

/// <summary>
/// Calls the public Frankfurter API (ECB reference rates). The HttpClient carries
/// the base address and the timeout (configured in Program.cs). This class adds
/// one retry for temporary failures and checks every response before trusting it.
/// </summary>
public class FrankfurterClient(HttpClient http, ILogger<FrankfurterClient> log)
{
    private const int MaxAttempts = 2;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(300);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private const string UnavailableMessage = "Exchange rate service is unavailable. Please try again later.";
    private const string InvalidMessage = "Exchange rate service returned an unexpected response.";

    private record FrankfurterResponse(decimal Amount, string? Base, DateOnly Date, Dictionary<string, decimal>? Rates);

    public async Task<RateResult> GetRateAsync(string from, string to, DateOnly date, CancellationToken ct)
    {
        var url = $"{date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}?base={from}&symbols={to}";

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                using var response = await http.GetAsync(url, ct);
                var status = (int)response.StatusCode;

                if (status >= 500)
                {
                    // Server-side problem: may be temporary, so retry.
                    log.LogWarning("Frankfurter {Url} attempt {Attempt}: HTTP {Status}", url, attempt, status);
                }
                else if (!response.IsSuccessStatusCode)
                {
                    // 4xx: the request itself is the problem. Retrying would give the same answer.
                    log.LogWarning("Frankfurter {Url}: HTTP {Status}, no retry", url, status);
                    return RateResult.Invalid($"No exchange rate available for {from} to {to} on {date:yyyy-MM-dd}.");
                }
                else
                {
                    var body = await response.Content.ReadAsStringAsync(ct);
                    return CheckResponse(body, from, to, date, url);
                }
            }
            catch (HttpRequestException ex)
            {
                log.LogWarning("Frankfurter {Url} attempt {Attempt}: network error {Error}", url, attempt, ex.Message);
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                // HttpClient reports its own timeout as TaskCanceledException.
                log.LogWarning("Frankfurter {Url} attempt {Attempt}: timed out", url, attempt);
            }

            if (attempt < MaxAttempts) await Task.Delay(RetryDelay, ct);
        }

        log.LogError("Frankfurter {Url}: unavailable after {Attempts} attempts", url, MaxAttempts);
        return RateResult.Unavailable(UnavailableMessage);
    }

    /// <summary>Returns the supported currencies, or null if the API can't be reached or answers badly.</summary>
    public async Task<IReadOnlyList<Currency>?> GetCurrenciesAsync(CancellationToken ct)
    {
        try
        {
            var map = await http.GetFromJsonAsync<Dictionary<string, string>>("currencies", Json, ct);
            return map?.Select(kv => new Currency { Code = kv.Key, Name = kv.Value }).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            log.LogWarning("Frankfurter currencies: {Error}", ex.Message);
            return null;
        }
    }

    private RateResult CheckResponse(string body, string from, string to, DateOnly invoiceDate, string url)
    {
        FrankfurterResponse? data;
        try
        {
            data = JsonSerializer.Deserialize<FrankfurterResponse>(body, Json);
        }
        catch (JsonException)
        {
            return Reject("body is not valid JSON");
        }

        if (data is null) return Reject("empty body");
        if (!string.Equals(data.Base, from, StringComparison.OrdinalIgnoreCase)) return Reject($"base is {data.Base}, expected {from}");
        if (data.Rates is null || !data.Rates.TryGetValue(to, out var rate)) return Reject($"no rate for {to}");
        if (rate <= 0) return Reject($"rate {rate} is not positive");
        if (data.Date > invoiceDate) return Reject($"rate date {data.Date} is after invoice date {invoiceDate}");

        log.LogInformation("Frankfurter {Url}: rate {Rate} dated {RateDate}", url, rate, data.Date);
        return new RateResult(RateOutcome.Ok, rate, data.Date, "OK");

        RateResult Reject(string reason)
        {
            log.LogWarning("Frankfurter {Url}: invalid response ({Reason})", url, reason);
            return RateResult.Invalid(InvalidMessage);
        }
    }
}
