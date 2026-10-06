using Bmp.Domain.Common;
using Bmp.Domain.Platform;

namespace Bmp.Domain.Core;

/// <summary>
/// ERD §4.2 (core.Tax), TAX-1, TAX-7, TAX-8. A tax linked to a catalogue template takes its rates from the catalogue
/// (CFG-5); a custom tax keeps its own effective-dated versions. Taxes are deactivated, never deleted (TAX-8).
/// </summary>
public sealed class Tax : TenantEntity, IHasRowVersion, IAudited
{
    private readonly List<TaxRateVersion> _rates = [];

    private Tax()
    {
        Code = Name = string.Empty;
    }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public string? NameAr { get; private set; }

    public TaxType TaxType { get; private set; }

    /// <summary>Set for taxes seeded from the platform catalogue; their rates are not stored here.</summary>
    public Guid? TaxTemplateId { get; private set; }

    public RecordStatus Status { get; private set; }

    public IReadOnlyCollection<TaxRateVersion> Rates => _rates;

    public byte[] RowVersion { get; private set; } = [];

    public bool IsActive => Status == RecordStatus.Active;

    public bool IsLinked => TaxTemplateId is not null;

    /// <summary>A custom tax. Zero-rated and exempt taxes are always 0% (TAX-2).</summary>
    public static Result<Tax> CreateCustom(string code, string name, string? nameAr, TaxType taxType, decimal rate, DateOnly effectiveFrom)
    {
        var tax = new Tax { Code = Branch.NormalizeCode(code), TaxType = taxType, Status = RecordStatus.Active };
        tax.Update(name, nameAr);
        var added = tax.AddRate(rate, effectiveFrom);
        return added.IsFailure ? added.Error : tax;
    }

    /// <summary>A tax that follows the catalogue (CFG-5).</summary>
    public static Tax CreateLinked(string code, string name, string? nameAr, TaxType taxType, Guid taxTemplateId)
    {
        var tax = new Tax { Code = Branch.NormalizeCode(code), TaxType = taxType, TaxTemplateId = taxTemplateId, Status = RecordStatus.Active };
        tax.Update(name, nameAr);
        return tax;
    }

    public void Update(string name, string? nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        NameAr = nameAr?.Trim();
    }

    public void Deactivate() => Status = RecordStatus.Inactive;

    public void Activate() => Status = RecordStatus.Active;

    /// <summary>
    /// TAX-7: a rate change is a new version starting on <paramref name="effectiveFrom"/>, which must be later than the
    /// last version's start. The previous open version ends where the new one begins; history is never edited.
    /// </summary>
    public Result AddRate(decimal rate, DateOnly effectiveFrom)
    {
        if (IsLinked)
        {
            return Error.BusinessRule("TAX-1", "Errors.Taxes.RatesComeFromCatalogue");
        }

        var invalid = ValidateRate(TaxType, rate);
        if (invalid is not null)
        {
            return invalid;
        }

        var latest = _rates.OrderBy(r => r.EffectiveFrom).LastOrDefault();
        if (latest is not null && effectiveFrom <= latest.EffectiveFrom)
        {
            return Error.BusinessRule("TAX-7", "Errors.Taxes.RateMustStartAfterLatest");
        }

        latest?.EndOn(effectiveFrom);
        _rates.Add(new TaxRateVersion(Id, rate, effectiveFrom));
        return Result.Success();
    }

    /// <summary>The rate in force on <paramref name="date"/> for a custom tax; null before the first version.</summary>
    public decimal? CustomRateOn(DateOnly date) =>
        _rates.Where(r => r.EffectiveFrom <= date && (r.EffectiveTo is null || date < r.EffectiveTo)).Select(r => (decimal?)r.Rate).FirstOrDefault();

    public static Error? ValidateRate(TaxType type, decimal rate) =>
        type == TaxType.Standard
            ? rate is >= 0 and <= 100 ? null : Error.Validation("TAX-1", "Errors.Validation", new Dictionary<string, string[]> { ["Rate"] = ["Errors.Taxes.RateRange"] })
            : rate == 0 ? null : Error.Validation("TAX-2", "Errors.Validation", new Dictionary<string, string[]> { ["Rate"] = ["Errors.Taxes.ZeroForExemptAndZeroRated"] });
}

/// <summary>ERD §4.2 (core.TaxRateVersion). End date is exclusive.</summary>
public sealed class TaxRateVersion : TenantEntity, IAudited
{
    private TaxRateVersion()
    {
    }

    internal TaxRateVersion(Guid taxId, decimal rate, DateOnly effectiveFrom)
    {
        TaxId = taxId;
        Rate = rate;
        EffectiveFrom = effectiveFrom;
    }

    public Guid TaxId { get; private set; }

    /// <summary>Percent: <c>5.0000</c> = 5%.</summary>
    public decimal Rate { get; private set; }

    public DateOnly EffectiveFrom { get; private set; }

    public DateOnly? EffectiveTo { get; private set; }

    internal void EndOn(DateOnly date) => EffectiveTo = date;
}

/// <summary>ERD §4.2 (core.TaxExemptionReason), TAX-3: an exempt line must carry one of these.</summary>
public sealed class TaxExemptionReason : TenantEntity, IAudited
{
    private TaxExemptionReason()
    {
        Code = Text = string.Empty;
    }

    public string Code { get; private set; }

    public string Text { get; private set; }

    public string? TextAr { get; private set; }

    public RecordStatus Status { get; private set; }

    public static TaxExemptionReason Create(string code, string text, string? textAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return new TaxExemptionReason { Code = Branch.NormalizeCode(code), Text = text.Trim(), TextAr = textAr?.Trim(), Status = RecordStatus.Active };
    }

    public void Deactivate() => Status = RecordStatus.Inactive;

    public void Activate() => Status = RecordStatus.Active;
}
