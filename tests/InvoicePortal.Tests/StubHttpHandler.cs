using System.Net;
using System.Text;

namespace InvoicePortal.Tests;

/// <summary>
/// Fake HTTP layer for tests. Returns the given responses in order (the last one
/// repeats) and counts how many requests were made. A response function may throw
/// TaskCanceledException to simulate a timeout.
/// </summary>
public sealed class StubHttpHandler(params Func<HttpRequestMessage, HttpResponseMessage>[] responses) : HttpMessageHandler
{
    public int Calls { get; private set; }
    public List<string> Urls { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var respond = responses[Math.Min(Calls, responses.Length - 1)];
        Calls++;
        Urls.Add(request.RequestUri!.ToString());
        return Task.FromResult(respond(request));
    }

    public HttpClient Client() => new(this) { BaseAddress = new Uri("http://frankfurter.test/v1/") };

    public static Func<HttpRequestMessage, HttpResponseMessage> Json(string body, HttpStatusCode status = HttpStatusCode.OK)
        => _ => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public static Func<HttpRequestMessage, HttpResponseMessage> Status(HttpStatusCode status)
        => _ => new HttpResponseMessage(status);

    public static Func<HttpRequestMessage, HttpResponseMessage> Timeout()
        => _ => throw new TaskCanceledException("simulated timeout");
}
