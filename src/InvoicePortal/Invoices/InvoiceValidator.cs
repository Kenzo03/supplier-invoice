namespace InvoicePortal.Invoices;

/// <summary>
/// Input rules for a supplier invoice. Pure function: no database or clock inside,
/// so every rule is easy to test. Returns field name → messages; empty means valid.
/// </summary>
public static class InvoiceValidator
{
    /// <summary>First date with ECB reference rates (the source behind Frankfurter).</summary>
    public static readonly DateOnly EarliestDate = new(1999, 1, 4);

    public const decimal MaxAmount = 999_999_999.99m;
    public const int MaxInvoiceNumberLength = 50;

    public static (string InvoiceNumber, string Currency) Normalize(CreateInvoiceRequest r)
        => ((r.InvoiceNumber ?? "").Trim(), (r.Currency ?? "").Trim().ToUpperInvariant());

    public static Dictionary<string, string[]> Validate(
        CreateInvoiceRequest r,
        IReadOnlySet<int> supplierIds,
        IReadOnlySet<string> currencyCodes,
        DateOnly today,
        string? baseCurrency = null)
    {
        var errors = new Dictionary<string, string[]>();
        var (number, currency) = Normalize(r);

        if (!supplierIds.Contains(r.SupplierId))
            errors["supplierId"] = ["Select a supplier from the list."];

        if (number.Length == 0)
            errors["invoiceNumber"] = ["Invoice number is required."];
        else if (number.Length > MaxInvoiceNumberLength)
            errors["invoiceNumber"] = [$"Invoice number must be {MaxInvoiceNumberLength} characters or fewer."];

        AddCurrencyError(errors, "currency", currency, currencyCodes);
        if (baseCurrency is not null)
            AddCurrencyError(errors, "baseCurrency", baseCurrency.Trim().ToUpperInvariant(), currencyCodes);

        if (r.Amount is not { } amount)
            errors["amount"] = ["Amount is required."];
        else if (amount <= 0)
            errors["amount"] = ["Amount must be greater than 0."];
        else if (amount > MaxAmount)
            errors["amount"] = ["Amount must not exceed 999,999,999.99."];
        else if (decimal.Round(amount, 2) != amount)
            errors["amount"] = ["Amount can have at most 2 decimals."];

        AddDateError(errors, r.InvoiceDate, today);

        return errors;
    }

    /// <summary>Only the rules a rate lookup needs: currency and date. Used by the rate preview.</summary>
    public static Dictionary<string, string[]> ValidateRateQuery(
        string? currency, DateOnly? date, IReadOnlySet<string> currencyCodes, DateOnly today, string? baseCurrency = null)
    {
        var errors = new Dictionary<string, string[]>();
        AddCurrencyError(errors, "currency", (currency ?? "").Trim().ToUpperInvariant(), currencyCodes);
        if (baseCurrency is not null)
            AddCurrencyError(errors, "baseCurrency", baseCurrency.Trim().ToUpperInvariant(), currencyCodes);
        AddDateError(errors, date, today);
        return errors;
    }

    private static void AddCurrencyError(Dictionary<string, string[]> errors, string field, string currency, IReadOnlySet<string> currencyCodes)
    {
        if (currencyCodes.Count == 0)
            errors[field] = ["Currency list is not available. Please try again later."];
        else if (currency.Length == 0)
            errors[field] = [$"{(field == "baseCurrency" ? "Company base currency" : "Currency")} is required."];
        else if (!currencyCodes.Contains(currency))
            errors[field] = [$"Unknown currency code '{currency}'."];
    }

    private static void AddDateError(Dictionary<string, string[]> errors, DateOnly? invoiceDate, DateOnly today)
    {
        if (invoiceDate is not { } date)
            errors["invoiceDate"] = ["Invoice date is required."];
        else if (date > today)
            errors["invoiceDate"] = ["Invoice date cannot be in the future."];
        else if (date < EarliestDate)
            errors["invoiceDate"] = ["Invoice date cannot be before 1999-01-04 (start of ECB exchange rates)."];
    }
}
