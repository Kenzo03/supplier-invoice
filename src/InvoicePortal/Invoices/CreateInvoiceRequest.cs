namespace InvoicePortal.Invoices;

/// <summary>What the portal form sends. Nullable fields, so a missing value becomes a validation error, not a crash.</summary>
public record CreateInvoiceRequest(
    int SupplierId,
    string? InvoiceNumber,
    string? Currency,
    decimal? Amount,
    DateOnly? InvoiceDate,
    string? BaseCurrency = null);
