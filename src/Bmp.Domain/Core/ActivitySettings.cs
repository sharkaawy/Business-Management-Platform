using Bmp.Domain.Common;

namespace Bmp.Domain.Core;

public enum StockCountMode
{
    Recompute,
    Freeze,
}

/// <summary>The settings an owner can change (Rules §16, CFG-6).</summary>
public sealed record ActivitySettingsValues(
    bool PricesIncludeTax,
    bool AllowNegativeStock,
    bool AllowSelfApproval,
    StockCountMode StockCountMode,
    int? ReturnWindowDays,
    int DefaultPaymentTermDays,
    string? InvoiceFooterText,
    string? InvoiceFooterTextAr);

/// <summary>ERD §3.4 (core.ActivitySettings): one row per Activity, created with the Activity (ACT-2).</summary>
public sealed class ActivitySettings : TenantEntity, IHasRowVersion, IAudited
{
    private ActivitySettings()
    {
    }

    /// <summary>TAX-4: tax-exclusive prices unless the Activity flips it.</summary>
    public bool PricesIncludeTax { get; private set; }

    /// <summary>Set when the first invoice is issued; <see cref="PricesIncludeTax"/> is fixed from then on.</summary>
    public DateTime? PricesIncludeTaxLockedAtUtc { get; private set; }

    public bool AllowNegativeStock { get; private set; }

    public bool AllowSelfApproval { get; private set; }

    public StockCountMode StockCountMode { get; private set; }

    /// <summary>Null = unlimited (RET-7).</summary>
    public int? ReturnWindowDays { get; private set; }

    public int DefaultPaymentTermDays { get; private set; }

    public string? InvoiceFooterText { get; private set; }

    public string? InvoiceFooterTextAr { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public static ActivitySettings CreateDefault() => new();

    public ActivitySettingsValues Values => new(
        PricesIncludeTax, AllowNegativeStock, AllowSelfApproval, StockCountMode, ReturnWindowDays, DefaultPaymentTermDays,
        InvoiceFooterText, InvoiceFooterTextAr);

    public static Error? Validate(ActivitySettingsValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var errors = new Dictionary<string, string[]>();
        if (values.ReturnWindowDays is < 0 or > 3650)
        {
            errors["ReturnWindowDays"] = ["Errors.Settings.ReturnWindowRange"];
        }

        if (values.DefaultPaymentTermDays is < 0 or > 3650)
        {
            errors["DefaultPaymentTermDays"] = ["Errors.Settings.PaymentTermRange"];
        }

        if (values.InvoiceFooterText?.Length > 1000)
        {
            errors["InvoiceFooterText"] = ["Errors.Settings.FooterTooLong"];
        }

        if (values.InvoiceFooterTextAr?.Length > 1000)
        {
            errors["InvoiceFooterTextAr"] = ["Errors.Settings.FooterTooLong"];
        }

        return errors.Count == 0 ? null : Error.Validation("CFG-6", "Errors.Validation", errors);
    }

    /// <summary>TAX-4: changing <see cref="PricesIncludeTax"/> is refused once the first invoice has been issued.</summary>
    public Result Apply(ActivitySettingsValues values)
    {
        if (Validate(values) is { } invalid)
        {
            return invalid;
        }

        if (values.PricesIncludeTax != PricesIncludeTax && PricesIncludeTaxLockedAtUtc is not null)
        {
            return Error.BusinessRule("TAX-4", "Errors.Settings.PricesIncludeTaxLocked");
        }

        PricesIncludeTax = values.PricesIncludeTax;
        AllowNegativeStock = values.AllowNegativeStock;
        AllowSelfApproval = values.AllowSelfApproval;
        StockCountMode = values.StockCountMode;
        ReturnWindowDays = values.ReturnWindowDays;
        DefaultPaymentTermDays = values.DefaultPaymentTermDays;
        InvoiceFooterText = Customer.Clean(values.InvoiceFooterText);
        InvoiceFooterTextAr = Customer.Clean(values.InvoiceFooterTextAr);
        return Result.Success();
    }

    /// <summary>Called by the invoice module when it issues the first invoice; idempotent.</summary>
    public void LockPricesIncludeTax(DateTime utcNow) => PricesIncludeTaxLockedAtUtc ??= utcNow;
}
