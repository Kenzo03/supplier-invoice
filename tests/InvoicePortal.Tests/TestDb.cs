using InvoicePortal.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace InvoicePortal.Tests;

/// <summary>
/// One SQLite in-memory database per test. The connection stays open for the
/// test's lifetime, so every context from NewContext() sees the same data.
/// </summary>
public sealed class TestDb : IDisposable
{
    private readonly SqliteConnection _connection;

    public DbContextOptions<AppDbContext> Options { get; }

    public TestDb()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        Options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;

        using var db = NewContext();
        db.Database.EnsureCreated();
        SeedData.Apply(db);
    }

    public AppDbContext NewContext() => new(Options);

    public void Dispose() => _connection.Dispose();
}
