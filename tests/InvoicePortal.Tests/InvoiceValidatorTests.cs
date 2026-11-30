using InvoicePortal.Invoices;

namespace InvoicePortal.Tests;

public class InvoiceValidatorTests
{
    private static readonly DateOnly Today = new(2026, 11, 30);
    private static readonly HashSet<int> Suppliers = [1, 2, 3, 4];
    private static readonly HashSet<string> Currencies = ["EUR", "USD", "JPY"];

    private static readonly CreateInvoiceRequest Valid =
        new(SupplierId: 1, InvoiceNumber: "INV-1001", Currency: "USD", Amount: 1000m, InvoiceDate: new DateOnly(2026, 11, 28));

    private static Dictionary<string, string[]> Validate(CreateInvoiceRequest r, HashSet<string>? currencies = null)
        => InvoiceValidator.Validate(r, Suppliers, currencies ?? Currencies, Today);

    private static void AssertOnlyError(CreateInvoiceRequest r, string field)
        => Assert.Equal([field], Validate(r).Keys);

    [Fact] public void Valid_request_has_no_errors() => Assert.Empty(Validate(Valid));

    [Fact] public void Unknown_supplier() => AssertOnlyError(Valid with { SupplierId = 99 }, "supplierId");
    [Fact] public void Missing_invoice_number() => AssertOnlyError(Valid with { InvoiceNumber = null }, "invoiceNumber");
    [Fact] public void Whitespace_invoice_number() => AssertOnlyError(Valid with { InvoiceNumber = "   " }, "invoiceNumber");
    [Fact] public void Invoice_number_over_50_characters() => AssertOnlyError(Valid with { InvoiceNumber = new string('A', 51) }, "invoiceNumber");
    [Fact] public void Unknown_currency() => AssertOnlyError(Valid with { Currency = "XXX" }, "currency");
    [Fact] public void Zero_amount() => AssertOnlyError(Valid with { Amount = 0m }, "amount");
    [Fact] public void Negative_amount() => AssertOnlyError(Valid with { Amount = -5m }, "amount");
    [Fact] public void Amount_with_three_decimals() => AssertOnlyError(Valid with { Amount = 10.005m }, "amount");
    [Fact] public void Amount_too_large() => AssertOnlyError(Valid with { Amount = 1_000_000_000m }, "amount");
    [Fact] public void Missing_invoice_date() => AssertOnlyError(Valid with { InvoiceDate = null }, "invoiceDate");
    [Fact] public void Future_invoice_date() => AssertOnlyError(Valid with { InvoiceDate = new DateOnly(2026, 12, 1) }, "invoiceDate");
    [Fact] public void Invoice_date_before_ecb_data() => AssertOnlyError(Valid with { InvoiceDate = new DateOnly(1999, 1, 3) }, "invoiceDate");

    [Fact]
    public void Today_and_earliest_date_are_allowed()
    {
        Assert.Empty(Validate(Valid with { InvoiceDate = Today }));
        Assert.Empty(Validate(Valid with { InvoiceDate = InvoiceValidator.EarliestDate }));
    }

    [Fact]
    public void Lowercase_currency_is_valid_and_normalized()
    {
        var request = Valid with { Currency = " usd ", InvoiceNumber = "  INV-1001 " };

        Assert.Empty(Validate(request));
        Assert.Equal(("INV-1001", "USD"), InvoiceValidator.Normalize(request));
    }

    [Fact]
    public void Empty_currency_list_reports_list_unavailable()
    {
        var errors = Validate(Valid, currencies: []);

        Assert.Equal(["currency"], errors.Keys);
        Assert.Contains("Currency list is not available. Please try again later.", errors["currency"]);
    }
}
