namespace Bmp.Domain.Platform;

/// <summary>ERD §3.2. Seeded; managed by the Platform Admin.</summary>
public sealed class Country
{
    private Country()
    {
        Code = NameKey = DefaultCurrencyCode = DefaultTimeZone = string.Empty;
    }

    public string Code { get; private set; }

    public string NameKey { get; private set; }

    public string DefaultCurrencyCode { get; private set; }

    /// <summary>IANA time zone id, e.g. <c>Asia/Muscat</c>.</summary>
    public string DefaultTimeZone { get; private set; }
}

/// <summary>ERD §3.2. <see cref="DecimalPlaces"/> follows the currency (GEN-4; OMR = 3).</summary>
public sealed class Currency
{
    private Currency()
    {
        Code = Symbol = string.Empty;
    }

    public string Code { get; private set; }

    public byte DecimalPlaces { get; private set; }

    public string Symbol { get; private set; }
}

/// <summary>ERD §3.6, docs/Modules.md §1.</summary>
public sealed class Module
{
    private Module()
    {
        Code = NameKey = string.Empty;
    }

    public string Code { get; private set; }

    public string NameKey { get; private set; }

    public bool IsCore { get; private set; }

    public int SortOrder { get; private set; }
}

/// <summary>PLN-4: <see cref="ModuleCode"/> requires <see cref="DependsOnModuleCode"/>.</summary>
public sealed class ModuleDependency
{
    private ModuleDependency()
    {
        ModuleCode = DependsOnModuleCode = string.Empty;
    }

    public string ModuleCode { get; private set; }

    public string DependsOnModuleCode { get; private set; }
}

/// <summary>ERD §3.6, docs/Permissions.md §2 (ROL-2..4).</summary>
public sealed class Permission
{
    private Permission()
    {
        Code = ModuleCode = NameKey = string.Empty;
    }

    public string Code { get; private set; }

    public string ModuleCode { get; private set; }

    public string NameKey { get; private set; }

    public bool IsSensitive { get; private set; }
}
