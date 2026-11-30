using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace InvoicePortal.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Currency> Currencies => Set<Currency>();
    public DbSet<SupplierInvoice> SupplierInvoices => Set<SupplierInvoice>();
    public DbSet<IntegrationLog> IntegrationLogs => Set<IntegrationLog>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Supplier>(e =>
        {
            e.HasIndex(s => s.Code).IsUnique();
            e.Property(s => s.Code).HasMaxLength(20);
            e.Property(s => s.Name).HasMaxLength(200);
        });

        model.Entity<Currency>(e =>
        {
            e.HasKey(c => c.Code);
            e.Property(c => c.Code).HasMaxLength(3);
            e.Property(c => c.Name).HasMaxLength(100);
        });

        model.Entity<SupplierInvoice>(e =>
        {
            // The duplicate rule, enforced by the database itself: one supplier
            // never sends the same invoice number twice. NOCASE makes
            // "INV-1001" and "inv-1001" the same number.
            e.Property(i => i.InvoiceNumber).HasMaxLength(50).UseCollation("NOCASE");
            e.HasIndex(i => new { i.SupplierId, i.InvoiceNumber }).IsUnique();

            e.HasOne(i => i.Supplier).WithMany().HasForeignKey(i => i.SupplierId);
            e.Property(i => i.Currency).HasMaxLength(3);
            e.Property(i => i.BaseCurrency).HasMaxLength(3);
            e.Property(i => i.RateSource).HasMaxLength(30);
            e.Property(i => i.CreatedAt).HasConversion(AsUtc);
        });

        model.Entity<IntegrationLog>(e =>
        {
            e.Property(l => l.Outcome).HasMaxLength(30);
            e.Property(l => l.InvoiceNumber).HasMaxLength(50);
            e.Property(l => l.Timestamp).HasConversion(AsUtc);
        });
    }

    // SQLite keeps no time zone. We always write UTC, so mark values as UTC when reading back.
    private static readonly ValueConverter<DateTime, DateTime> AsUtc =
        new(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}
