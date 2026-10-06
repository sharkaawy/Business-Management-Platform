using Bmp.Domain.Common;

namespace Bmp.Domain.Core;

/// <summary>Active or switched off. Master data is deactivated, never deleted once used (GEN-5).</summary>
public enum RecordStatus
{
    Active,
    Inactive,
}

/// <summary>ERD §3 (core.Branch), BRN-1..8.</summary>
public sealed class Branch : TenantEntity, IHasRowVersion, IAudited
{
    private Branch()
    {
        Code = Name = string.Empty;
    }

    /// <summary>Unique per Activity (BRN-2).</summary>
    public string Code { get; private set; }

    public string Name { get; private set; }

    public string? NameAr { get; private set; }

    /// <summary>BRN-1: exactly one main branch per Activity; it cannot be deactivated.</summary>
    public bool IsMain { get; private set; }

    public RecordStatus Status { get; private set; }

    public string? Phone { get; private set; }

    public string? AddressLine { get; private set; }

    public string? City { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public bool IsActive => Status == RecordStatus.Active;

    public static Branch Create(string code, string name, string? nameAr, string? phone, string? addressLine, string? city, bool isMain = false)
    {
        var branch = new Branch { Code = NormalizeCode(code), IsMain = isMain, Status = RecordStatus.Active };
        branch.Apply(name, nameAr, phone, addressLine, city);
        return branch;
    }

    public void Update(string name, string? nameAr, string? phone, string? addressLine, string? city) => Apply(name, nameAr, phone, addressLine, city);

    /// <summary>BRN-1: the main branch stays active. Other rules (open drafts, BRN-8) are checked by the caller.</summary>
    public Result Deactivate()
    {
        if (IsMain)
        {
            return Error.BusinessRule("BRN-1", "Errors.Branches.MainCannotBeDeactivated");
        }

        Status = RecordStatus.Inactive;
        return Result.Success();
    }

    public void Activate() => Status = RecordStatus.Active;

    /// <summary>Moving the main flag is done by the handler in two steps, because the unique index allows only one at a time.</summary>
    public void SetMain(bool isMain)
    {
        if (isMain && !IsActive)
        {
            throw new DomainException("An inactive branch cannot be the main branch.");
        }

        IsMain = isMain;
    }

    public static string NormalizeCode(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        return code.Trim().ToUpperInvariant();
    }

    private void Apply(string name, string? nameAr, string? phone, string? addressLine, string? city)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        NameAr = nameAr?.Trim();
        Phone = phone?.Trim();
        AddressLine = addressLine?.Trim();
        City = city?.Trim();
    }
}

/// <summary>ERD §3 (core.Warehouse). Inventory is independent per warehouse and each belongs to one branch (BRN-6).</summary>
public sealed class Warehouse : TenantEntity, IHasRowVersion, IAudited
{
    private readonly List<WarehouseLocation> _locations = [];

    private Warehouse()
    {
        Code = Name = string.Empty;
    }

    public Guid BranchId { get; private set; }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public string? NameAr { get; private set; }

    public RecordStatus Status { get; private set; }

    /// <summary>NULL = inherit the Activity setting (STK-11).</summary>
    public bool? AllowNegativeStock { get; private set; }

    /// <summary>A count in Freeze mode blocks movements (CNT-2).</summary>
    public bool IsFrozen { get; private set; }

    public IReadOnlyCollection<WarehouseLocation> Locations => _locations;

    public byte[] RowVersion { get; private set; } = [];

    public bool IsActive => Status == RecordStatus.Active;

    public static Warehouse Create(Guid branchId, string code, string name, string? nameAr, bool? allowNegativeStock = null)
    {
        if (branchId == Guid.Empty)
        {
            throw new DomainException("A warehouse belongs to a branch (BRN-6).");
        }

        var warehouse = new Warehouse { BranchId = branchId, Code = Branch.NormalizeCode(code), Status = RecordStatus.Active };
        warehouse.Update(name, nameAr, allowNegativeStock);
        return warehouse;
    }

    public void Update(string name, string? nameAr, bool? allowNegativeStock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        NameAr = nameAr?.Trim();
        AllowNegativeStock = allowNegativeStock;
    }

    public void Deactivate() => Status = RecordStatus.Inactive;

    public void Activate() => Status = RecordStatus.Active;

    /// <summary>CNT-2: a count in Freeze mode blocks movements until it ends.</summary>
    public void Freeze() => IsFrozen = true;

    public void Unfreeze() => IsFrozen = false;

    public Result AddLocation(string code, string name)
    {
        var normalized = Branch.NormalizeCode(code);
        if (_locations.Any(l => l.Code == normalized))
        {
            return Error.Conflict("WRH-2", "Errors.Warehouses.LocationCodeTaken");
        }

        _locations.Add(new WarehouseLocation(Id, normalized, name));
        return Result.Success();
    }
}

/// <summary>ERD §3 (core.WarehouseLocation): a bin or shelf inside a warehouse. Unique code per warehouse.</summary>
public sealed class WarehouseLocation : TenantEntity, IAudited
{
    private WarehouseLocation()
    {
        Code = Name = string.Empty;
    }

    internal WarehouseLocation(Guid warehouseId, string code, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        WarehouseId = warehouseId;
        Code = code;
        Name = name.Trim();
        Status = RecordStatus.Active;
    }

    public Guid WarehouseId { get; private set; }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public RecordStatus Status { get; private set; }

    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
    }

    public void Deactivate() => Status = RecordStatus.Inactive;

    public void Activate() => Status = RecordStatus.Active;
}
