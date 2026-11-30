namespace InvoicePortal.Data;

/// <summary>Master data: a supplier we receive invoices from (seeded).</summary>
public class Supplier
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
}

/// <summary>Master data: a currency the exchange-rate API supports (synced from Frankfurter).</summary>
public class Currency
{
    public required string Code { get; set; }
    public required string Name { get; set; }
}

/// <summary>The fictional ERP record: a supplier invoice converted to the company base currency.</summary>
public class SupplierInvoice
{
    public int Id { get; set; }
    public int SupplierId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] // navigation for EF only; keeps "supplier": null out of API responses
    public Supplier? Supplier { get; set; }
    public required string InvoiceNumber { get; set; }
    public DateOnly InvoiceDate { get; set; }
    public required string Currency { get; set; }
    public decimal Amount { get; set; }
    public required string BaseCurrency { get; set; }
    public decimal ExchangeRate { get; set; }
    public DateOnly RateDate { get; set; }
    public decimal BaseAmount { get; set; }
    public required string RateSource { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>One row per processing attempt, whatever the outcome.</summary>
public class IntegrationLog
{
    public int Id { get; set; }
    public DateTime Timestamp { get; set; }
    public int? SupplierId { get; set; }
    public string? InvoiceNumber { get; set; }
    public required string Outcome { get; set; }
    public required string Message { get; set; }
    public long DurationMs { get; set; }
    public int? InvoiceId { get; set; }
}
