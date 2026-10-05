using Bmp.Domain.Common;

namespace Bmp.Domain.Platform;

public enum CatalogStatus
{
    Active,
    Inactive,
}

public enum BillingCycle
{
    Monthly,
    Yearly,
}

public enum LimitUnit
{
    Count,
    Megabytes,
}

public enum TaxType
{
    Standard,
    ZeroRated,
    Exempt,
}

/// <summary>ERD §3.7. Seeded; edited at runtime by the Platform Admin (CFG-2). Monthly and yearly are separate rows.</summary>
public sealed class Plan
{
    private Plan()
    {
        Code = Name = CurrencyCode = string.Empty;
    }

    public Guid Id { get; private set; }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public bool IsTrial { get; private set; }

    /// <summary>SUB-3. Required (&gt; 0) for a trial plan.</summary>
    public int? TrialDays { get; private set; }

    /// <summary>Null for the trial plan.</summary>
    public BillingCycle? BillingCycle { get; private set; }

    public Money Price { get; private set; }

    public string CurrencyCode { get; private set; }

    public bool IsPublic { get; private set; }

    public CatalogStatus Status { get; private set; }
}

/// <summary>PLN-1.</summary>
public sealed class PlanModule
{
    private PlanModule()
    {
        ModuleCode = string.Empty;
    }

    public Guid PlanId { get; private set; }

    public string ModuleCode { get; private set; }
}

/// <summary>PLN-7. The six limits the platform knows.</summary>
public sealed class LimitDefinition
{
    private LimitDefinition()
    {
        Key = NameKey = string.Empty;
    }

    public string Key { get; private set; }

    public string NameKey { get; private set; }

    public LimitUnit Unit { get; private set; }
}

/// <summary>PLN-7: <c>Value</c> null or -1 means unlimited.</summary>
public sealed class PlanLimit
{
    private PlanLimit()
    {
        LimitKey = string.Empty;
    }

    public Guid PlanId { get; private set; }

    public string LimitKey { get; private set; }

    public long? Value { get; private set; }

    public bool IsUnlimited => Value is null or -1;
}

/// <summary>ERD §3.2 (CFG-4). Country tax templates managed by the Platform Admin; Activity taxes link to them.</summary>
public sealed class TaxTemplate
{
    private TaxTemplate()
    {
        CountryCode = Code = NameKey = string.Empty;
    }

    public Guid Id { get; private set; }

    public string CountryCode { get; private set; }

    public string Code { get; private set; }

    public string NameKey { get; private set; }

    public TaxType TaxType { get; private set; }

    public CatalogStatus Status { get; private set; }
}

/// <summary>Effective-dated rate (CFG-4): a rate change is a new row, never an edit of history.</summary>
public sealed class TaxTemplateRate
{
    private TaxTemplateRate()
    {
    }

    public Guid TaxTemplateId { get; private set; }

    /// <summary>Percent: <c>5.0000</c> = 5%.</summary>
    public decimal Rate { get; private set; }

    public DateOnly EffectiveFrom { get; private set; }

    public DateOnly? EffectiveTo { get; private set; }
}

/// <summary>ERD §3.6. One row per system role; copied into each Activity as a <see cref="Role"/> (ACT-2).</summary>
public sealed class SystemRoleTemplate
{
    private SystemRoleTemplate()
    {
        Key = NameKey = string.Empty;
    }

    public string Key { get; private set; }

    public string NameKey { get; private set; }

    public BranchScope DefaultBranchScope { get; private set; }

    public decimal? MaxDiscountPercent { get; private set; }
}

public sealed class SystemRoleTemplatePermission
{
    private SystemRoleTemplatePermission()
    {
        TemplateKey = PermissionCode = string.Empty;
    }

    public string TemplateKey { get; private set; }

    public string PermissionCode { get; private set; }
}
