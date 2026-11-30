using InvoicePortal.Invoices;

namespace InvoicePortal.Tests;

public class MoneyTests
{
    [Fact]
    public void Converts_with_two_decimals()
        => Assert.Equal(912.66m, Money.ToBaseAmount(1000m, 0.91266m));

    [Fact]
    public void Midpoint_rounds_away_from_zero_not_to_even()
        => Assert.Equal(10.01m, Money.ToBaseAmount(1m, 10.005m));
}
