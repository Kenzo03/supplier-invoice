namespace InvoicePortal.Invoices;

public static class Money
{
    /// <summary>
    /// Converts to the base currency with decimal math (never double) and rounds to
    /// 2 decimals away from zero, the commercial rule. .NET's default is banker's
    /// rounding (to even), which would turn 10.005 into 10.00 instead of 10.01.
    /// </summary>
    public static decimal ToBaseAmount(decimal amount, decimal rate)
        => Math.Round(amount * rate, 2, MidpointRounding.AwayFromZero);
}
