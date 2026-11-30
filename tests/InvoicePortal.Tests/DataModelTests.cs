using InvoicePortal.Data;
using Microsoft.EntityFrameworkCore;

namespace InvoicePortal.Tests;

public class DataModelTests
{
    [Fact]
    public void Seed_inserts_four_suppliers()
    {
        using var t = new TestDb();
        Assert.Equal(4, t.NewContext().Suppliers.Count());
    }

    [Fact]
    public void Unique_index_rejects_same_supplier_and_invoice_number_ignoring_case()
    {
        using var t = new TestDb();
        using var db = t.NewContext();
        db.SupplierInvoices.Add(NewInvoice(supplierId: 1, number: "INV-1001"));
        db.SaveChanges();

        db.SupplierInvoices.Add(NewInvoice(supplierId: 1, number: "inv-1001"));

        Assert.Throws<DbUpdateException>(() => db.SaveChanges());
    }

    [Fact]
    public void Same_invoice_number_for_another_supplier_is_allowed()
    {
        using var t = new TestDb();
        using var db = t.NewContext();
        db.SupplierInvoices.Add(NewInvoice(supplierId: 1, number: "INV-1001"));
        db.SupplierInvoices.Add(NewInvoice(supplierId: 2, number: "INV-1001"));

        db.SaveChanges();

        Assert.Equal(2, db.SupplierInvoices.Count());
    }

    [Fact]
    public void Timestamps_read_back_as_utc()
    {
        // SQLite stores DateTime as text without a time zone. Without a converter EF
        // reads it back as Kind=Unspecified, and the browser then shows it 7 hours off.
        using var t = new TestDb();
        using (var db = t.NewContext())
        {
            db.SupplierInvoices.Add(NewInvoice(supplierId: 1, number: "INV-1001"));
            db.IntegrationLogs.Add(new IntegrationLog { Timestamp = DateTime.UtcNow, Outcome = "Created", Message = "x" });
            db.SaveChanges();
        }

        using var read = t.NewContext();
        Assert.Equal(DateTimeKind.Utc, read.SupplierInvoices.Single().CreatedAt.Kind);
        Assert.Equal(DateTimeKind.Utc, read.IntegrationLogs.Single().Timestamp.Kind);
    }

    private static SupplierInvoice NewInvoice(int supplierId, string number) => new()
    {
        SupplierId = supplierId,
        InvoiceNumber = number,
        InvoiceDate = new DateOnly(2026, 11, 28),
        Currency = "USD",
        Amount = 1000m,
        BaseCurrency = "EUR",
        ExchangeRate = 0.91266m,
        RateDate = new DateOnly(2026, 11, 27),
        BaseAmount = 912.66m,
        RateSource = "Frankfurter/ECB",
        CreatedAt = new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc),
    };
}
