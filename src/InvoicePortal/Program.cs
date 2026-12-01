using System.Globalization;
using InvoicePortal;
using InvoicePortal.Data;
using InvoicePortal.Integration;
using InvoicePortal.Invoices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// --- Services ------------------------------------------------------------
builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(config.GetConnectionString("Default")));
builder.Services.AddHttpClient<FrankfurterClient>(http =>
{
    http.BaseAddress = new Uri(config["Frankfurter:BaseUrl"]!);
    http.Timeout = TimeSpan.FromSeconds(config.GetValue("Frankfurter:TimeoutSeconds", 5));
});
builder.Services.Configure<CompanyOptions>(config.GetSection("Company"));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<InvoiceService>();

var app = builder.Build();

// --- Startup: create the database, seed suppliers, sync currencies -------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
    SeedData.Apply(db);
    await CurrencySync.RunAsync(db, scope.ServiceProvider.GetRequiredService<FrankfurterClient>(), app.Logger, CancellationToken.None);
}

// --- The portal page (wwwroot/index.html) --------------------------------
app.UseDefaultFiles();
app.UseStaticFiles();

// --- API -------------------------------------------------------------------
var api = app.MapGroup("/api");

api.MapGet("/config", (IOptions<CompanyOptions> company)
    => new { baseCurrency = company.Value.BaseCurrency.ToUpperInvariant() });

api.MapGet("/suppliers", (AppDbContext db)
    => db.Suppliers.OrderBy(s => s.Code).ToListAsync());

api.MapGet("/currencies", (AppDbContext db)
    => db.Currencies.OrderBy(c => c.Code).ToListAsync());

api.MapGet("/invoices", (AppDbContext db) => db.SupplierInvoices
    .OrderByDescending(i => i.Id)
    .Select(i => new
    {
        i.Id, i.SupplierId, SupplierName = i.Supplier!.Name, i.InvoiceNumber, i.InvoiceDate,
        i.Currency, i.Amount, i.BaseCurrency, i.ExchangeRate, i.RateDate, i.BaseAmount, i.RateSource, i.CreatedAt,
    })
    .ToListAsync());

api.MapGet("/logs", (AppDbContext db)
    => db.IntegrationLogs.OrderByDescending(l => l.Id).Take(50).ToListAsync());

// Rate preview for the form: GET /api/rates?currency=USD&baseCurrency=EUR&date=2026-11-28
api.MapGet("/rates", async (string? currency, DateOnly? date, string? baseCurrency, InvoiceService service, CancellationToken ct) =>
{
    var p = await service.PreviewRateAsync(currency, date, ct, baseCurrency);
    if (p.Errors is not null) return Results.ValidationProblem(p.Errors);
    return p.Outcome switch
    {
        RateOutcome.Ok => Results.Ok(new
        {
            rate = p.Rate,
            rateText = p.Rate.ToString(CultureInfo.InvariantCulture),
            rateDate = p.RateDate,
            source = p.Source,
            baseCurrency = p.BaseCurrency,
        }),
        RateOutcome.Unavailable => Results.Json(new { message = p.Message }, statusCode: StatusCodes.Status503ServiceUnavailable),
        _ => Results.Json(new { message = p.Message }, statusCode: StatusCodes.Status502BadGateway),
    };
});

api.MapPost("/invoices", async (CreateInvoiceRequest request, InvoiceService service, CancellationToken ct) =>
{
    var result = await service.CreateAsync(request, ct);
    return result.Outcome switch
    {
        ProcessOutcome.Created => Results.Created($"/api/invoices/{result.Invoice!.Id}",
            new { message = result.Message, invoice = result.Invoice }),
        ProcessOutcome.ValidationFailed => Results.ValidationProblem(result.Errors!, title: result.Message),
        ProcessOutcome.Duplicate => Results.Conflict(new { message = result.Message, invoice = result.Invoice }),
        ProcessOutcome.ApiUnavailable => Results.Json(new { message = result.Message }, statusCode: StatusCodes.Status503ServiceUnavailable),
        ProcessOutcome.ApiInvalidResponse => Results.Json(new { message = result.Message }, statusCode: StatusCodes.Status502BadGateway),
        _ => Results.StatusCode(StatusCodes.Status500InternalServerError),
    };
});

app.Run();
