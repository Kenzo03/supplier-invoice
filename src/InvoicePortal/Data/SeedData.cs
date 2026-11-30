namespace InvoicePortal.Data;

public static class SeedData
{
    /// <summary>Inserts the fictional suppliers once, when the table is empty.</summary>
    public static void Apply(AppDbContext db)
    {
        if (db.Suppliers.Any()) return;

        db.Suppliers.AddRange(
            new Supplier { Code = "SUP-001", Name = "Acme Office Supplies" },
            new Supplier { Code = "SUP-002", Name = "Nordic Paper AB" },
            new Supplier { Code = "SUP-003", Name = "Tokyo Parts KK" },
            new Supplier { Code = "SUP-004", Name = "Jakarta Logistics PT" });
        db.SaveChanges();
    }
}
