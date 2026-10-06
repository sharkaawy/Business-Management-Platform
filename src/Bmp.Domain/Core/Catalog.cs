using Bmp.Domain.Common;

namespace Bmp.Domain.Core;

/// <summary>ERD §4.2 (core.Unit). Tenant-owned and seeded on Activity creation (E-9).</summary>
public sealed class Unit : TenantEntity, IHasRowVersion, IAudited
{
    private Unit()
    {
        Code = Name = string.Empty;
    }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public string? NameAr { get; private set; }

    /// <summary>False for countable units (Piece, Box): quantities in this unit must be whole numbers.</summary>
    public bool AllowsFraction { get; private set; }

    public RecordStatus Status { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public bool IsActive => Status == RecordStatus.Active;

    public static Unit Create(string code, string name, string? nameAr, bool allowsFraction)
    {
        var unit = new Unit { Code = Branch.NormalizeCode(code), Status = RecordStatus.Active };
        unit.Update(name, nameAr, allowsFraction);
        return unit;
    }

    public void Update(string name, string? nameAr, bool allowsFraction)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        NameAr = nameAr?.Trim();
        AllowsFraction = allowsFraction;
    }

    public void Deactivate() => Status = RecordStatus.Inactive;

    public void Activate() => Status = RecordStatus.Active;
}

/// <summary>ERD §4.2 (core.Category). A tree (MST-7): the handler rejects cycles before calling <see cref="MoveUnder"/>.</summary>
public sealed class Category : TenantEntity, IHasRowVersion, IAudited
{
    private Category()
    {
        Name = string.Empty;
    }

    public Guid? ParentId { get; private set; }

    /// <summary>Optional; unique per Activity when present.</summary>
    public string? Code { get; private set; }

    public string Name { get; private set; }

    public string? NameAr { get; private set; }

    public RecordStatus Status { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public bool IsActive => Status == RecordStatus.Active;

    public static Category Create(Guid? parentId, string? code, string name, string? nameAr)
    {
        var category = new Category { ParentId = parentId, Code = NormalizeOptionalCode(code), Status = RecordStatus.Active };
        category.Update(name, nameAr);
        return category;
    }

    public void Update(string name, string? nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        NameAr = nameAr?.Trim();
    }

    public void MoveUnder(Guid? parentId)
    {
        if (parentId == Id)
        {
            throw new DomainException("A category cannot be its own parent.");
        }

        ParentId = parentId;
    }

    public void Deactivate() => Status = RecordStatus.Inactive;

    public void Activate() => Status = RecordStatus.Active;

    public static string? NormalizeOptionalCode(string? code) => string.IsNullOrWhiteSpace(code) ? null : Branch.NormalizeCode(code);
}
