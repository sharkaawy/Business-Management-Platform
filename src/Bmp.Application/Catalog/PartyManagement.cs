using System.Text.RegularExpressions;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Querying;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Catalog;

public sealed record PartyInput(
    string Code, string Name, string? NameAr, string? TaxNumber, string? Phone, string? Email, string? AddressLine, string? City,
    string? Notes, int? PaymentTermDays)
{
    internal PartyDetails Details => new(Name, NameAr, TaxNumber, Phone, Email, AddressLine, City, Notes);
}

public sealed record ListCustomersQuery(string? Search = null, PageRequest? Page = null) : IQuery<Result<IReadOnlyList<CustomerView>>>;

public sealed record CustomerView(
    Guid Id, string Code, string Name, string? NameAr, CustomerType CustomerType, string? TaxNumber, string? Phone, string? Email,
    string? AddressLine, string? City, decimal? CreditLimit, int? PaymentTermDays, RecordStatus Status, string? Notes);

/// <summary>MST-2: a credit limit needs <c>Customers.ManageCreditLimit</c> as well as <c>Customers.Manage</c>.</summary>
public sealed record CreateCustomerCommand(PartyInput Party, CustomerType CustomerType, decimal? CreditLimit) : ICommand<Result<Guid>>;

/// <summary>Changing <paramref name="CreditLimit"/> needs <c>Customers.ManageCreditLimit</c>; the other fields do not.</summary>
public sealed record UpdateCustomerCommand(Guid Id, PartyInput Party, CustomerType CustomerType, decimal? CreditLimit) : ICommand<Result>;

public sealed record SetCustomerStatusCommand(Guid Id, bool Active) : ICommand<Result>;

public sealed record ListSuppliersQuery(string? Search = null, PageRequest? Page = null) : IQuery<Result<IReadOnlyList<SupplierView>>>;

public sealed record SupplierView(
    Guid Id, string Code, string Name, string? NameAr, string? TaxNumber, string? Phone, string? Email, string? AddressLine,
    string? City, int? PaymentTermDays, string? BankDetails, RecordStatus Status, string? Notes);

public sealed record CreateSupplierCommand(PartyInput Party, string? BankDetails) : ICommand<Result<Guid>>;

public sealed record UpdateSupplierCommand(Guid Id, PartyInput Party, string? BankDetails) : ICommand<Result>;

public sealed record SetSupplierStatusCommand(Guid Id, bool Active) : ICommand<Result>;

internal static partial class PartyRules
{
    /// <summary>Format check only (letters, digits, dashes); the registry behind it is the tax authority's.</summary>
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9-]{0,49}$")]
    private static partial Regex TaxNumberPattern();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailPattern();

    public static Error? Validate(PartyInput party, decimal? creditLimit = null)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(party.Name))
        {
            errors["Name"] = ["Errors.Required"];
        }

        if (!string.IsNullOrWhiteSpace(party.TaxNumber) && !TaxNumberPattern().IsMatch(party.TaxNumber.Trim()))
        {
            errors["TaxNumber"] = ["Errors.Parties.TaxNumberFormat"];
        }

        if (!string.IsNullOrWhiteSpace(party.Email) && (party.Email.Trim().Length > 256 || !EmailPattern().IsMatch(party.Email.Trim())))
        {
            errors["Email"] = ["Errors.Parties.EmailFormat"];
        }

        if (party.PaymentTermDays is < 0 or > 3650)
        {
            errors["PaymentTermDays"] = ["Errors.Parties.PaymentTermRange"];
        }

        if (creditLimit is < 0)
        {
            errors["CreditLimit"] = ["Errors.Parties.CreditLimitNegative"];
        }

        return errors.Count == 0 ? null : Error.Validation("MST-1", "Errors.Validation", errors);
    }

    public static Error? ValidateCode(string code) => BranchRules.ValidateCode(code);

    public static string? Like(string? search) => string.IsNullOrWhiteSpace(search) ? null : search.Trim();

    public static Money? ToMoney(decimal? amount) => amount is { } a ? Money.Of(a) : null;
}

[RequiresPermission(Permissions.Customers.View)]
[RequiresModule(ModuleCodes.Customers)]
public sealed class ListCustomersHandler(IAppDbContext db) : IHandler<ListCustomersQuery, Result<IReadOnlyList<CustomerView>>>
{
    public async Task<Result<IReadOnlyList<CustomerView>>> HandleAsync(ListCustomersQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var query = db.Set<Customer>().AsNoTracking();
        if (PartyRules.Like(request.Search) is { } term)
        {
            query = query.Where(c => c.Name.Contains(term) || c.Code.Contains(term) || (c.Phone != null && c.Phone.Contains(term)));
        }

        var customers = await query.OrderBy(c => c.Name).ThenBy(c => c.Id).SliceAsync(request.Page, cancellationToken);
        return Result.Success(customers.Map(c => new CustomerView(
            c.Id, c.Code, c.Name, c.NameAr, c.CustomerType, c.TaxNumber, c.Phone, c.Email, c.AddressLine, c.City,
            c.CreditLimit?.Amount, c.PaymentTermDays, c.Status, c.Notes)));
    }
}

[RequiresPermission(Permissions.Customers.Manage)]
[RequiresModule(ModuleCodes.Customers)]
public sealed class CreateCustomerHandler(IAppDbContext db, IPermissionService permissions, IAuditWriter audit) : IHandler<CreateCustomerCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateCustomerCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invalid = PartyRules.ValidateCode(request.Party.Code) ?? PartyRules.Validate(request.Party, request.CreditLimit);
        if (invalid is not null)
        {
            return invalid;
        }

        if (request.CreditLimit is not null && (await permissions.GetAccessAsync(cancellationToken))?.Has(Permissions.Customers.ManageCreditLimit) != true)
        {
            return Error.Forbidden("MST-2", "Errors.Customers.CreditLimitPermission");
        }

        var code = Branch.NormalizeCode(request.Party.Code);
        if (await db.Set<Customer>().AnyAsync(c => c.Code == code, cancellationToken))
        {
            return Error.Conflict("MST-1", "Errors.Customers.CodeTaken");
        }

        var customer = Customer.Create(code, request.CustomerType, request.Party.Details, PartyRules.ToMoney(request.CreditLimit), request.Party.PaymentTermDays);
        db.Set<Customer>().Add(customer);
        audit.Record("Customer.Created", nameof(Customer), customer.Id.ToString(), newValues: new { customer.Code, customer.Name, request.CreditLimit });
        await db.SaveChangesAsync(cancellationToken);
        return customer.Id;
    }
}

[RequiresPermission(Permissions.Customers.Manage)]
[RequiresModule(ModuleCodes.Customers)]
public sealed class UpdateCustomerHandler(IAppDbContext db, IPermissionService permissions, IAuditWriter audit) : IHandler<UpdateCustomerCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateCustomerCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (PartyRules.Validate(request.Party, request.CreditLimit) is { } invalid)
        {
            return invalid;
        }

        var customer = await db.Set<Customer>().SingleOrDefaultAsync(c => c.Id == request.Id, cancellationToken);
        if (customer is null)
        {
            return Error.NotFound("MST-1", "Errors.Customers.NotFound");
        }

        var limit = PartyRules.ToMoney(request.CreditLimit);
        var before = customer.CreditLimit;
        if (limit != before && (await permissions.GetAccessAsync(cancellationToken))?.Has(Permissions.Customers.ManageCreditLimit) != true)
        {
            return Error.Forbidden("MST-2", "Errors.Customers.CreditLimitPermission");
        }

        customer.Update(request.CustomerType, request.Party.Details, limit, request.Party.PaymentTermDays);
        audit.Record("Customer.Updated", nameof(Customer), customer.Id.ToString(),
            new { CreditLimit = before?.Amount }, new { customer.Name, CreditLimit = limit?.Amount });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Customers.Manage)]
[RequiresModule(ModuleCodes.Customers)]
public sealed class SetCustomerStatusHandler(IAppDbContext db, IAuditWriter audit) : IHandler<SetCustomerStatusCommand, Result>
{
    public async Task<Result> HandleAsync(SetCustomerStatusCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var customer = await db.Set<Customer>().SingleOrDefaultAsync(c => c.Id == request.Id, cancellationToken);
        if (customer is null)
        {
            return Error.NotFound("MST-1", "Errors.Customers.NotFound");
        }

        if (request.Active)
        {
            customer.Activate();
        }
        else
        {
            customer.Deactivate();
        }

        audit.Record(request.Active ? "Customer.Activated" : "Customer.Deactivated", nameof(Customer), customer.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Suppliers.View)]
[RequiresModule(ModuleCodes.Suppliers)]
public sealed class ListSuppliersHandler(IAppDbContext db) : IHandler<ListSuppliersQuery, Result<IReadOnlyList<SupplierView>>>
{
    public async Task<Result<IReadOnlyList<SupplierView>>> HandleAsync(ListSuppliersQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var query = db.Set<Supplier>().AsNoTracking();
        if (PartyRules.Like(request.Search) is { } term)
        {
            query = query.Where(s => s.Name.Contains(term) || s.Code.Contains(term) || (s.Phone != null && s.Phone.Contains(term)));
        }

        var suppliers = await query.OrderBy(s => s.Name).ThenBy(s => s.Id).SliceAsync(request.Page, cancellationToken);
        return Result.Success(suppliers.Map(s => new SupplierView(
            s.Id, s.Code, s.Name, s.NameAr, s.TaxNumber, s.Phone, s.Email, s.AddressLine, s.City, s.PaymentTermDays, s.BankDetails, s.Status, s.Notes)));
    }
}

[RequiresPermission(Permissions.Suppliers.Manage)]
[RequiresModule(ModuleCodes.Suppliers)]
public sealed class CreateSupplierHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CreateSupplierCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateSupplierCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invalid = PartyRules.ValidateCode(request.Party.Code) ?? PartyRules.Validate(request.Party);
        if (invalid is not null)
        {
            return invalid;
        }

        var code = Branch.NormalizeCode(request.Party.Code);
        if (await db.Set<Supplier>().AnyAsync(s => s.Code == code, cancellationToken))
        {
            return Error.Conflict("MST-1", "Errors.Suppliers.CodeTaken");
        }

        var supplier = Supplier.Create(code, request.Party.Details, request.Party.PaymentTermDays, request.BankDetails);
        db.Set<Supplier>().Add(supplier);
        audit.Record("Supplier.Created", nameof(Supplier), supplier.Id.ToString(), newValues: new { supplier.Code, supplier.Name });
        await db.SaveChangesAsync(cancellationToken);
        return supplier.Id;
    }
}

[RequiresPermission(Permissions.Suppliers.Manage)]
[RequiresModule(ModuleCodes.Suppliers)]
public sealed class UpdateSupplierHandler(IAppDbContext db, IAuditWriter audit) : IHandler<UpdateSupplierCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateSupplierCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (PartyRules.Validate(request.Party) is { } invalid)
        {
            return invalid;
        }

        var supplier = await db.Set<Supplier>().SingleOrDefaultAsync(s => s.Id == request.Id, cancellationToken);
        if (supplier is null)
        {
            return Error.NotFound("MST-1", "Errors.Suppliers.NotFound");
        }

        supplier.Update(request.Party.Details, request.Party.PaymentTermDays, request.BankDetails);
        audit.Record("Supplier.Updated", nameof(Supplier), supplier.Id.ToString(), newValues: new { supplier.Name });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Suppliers.Manage)]
[RequiresModule(ModuleCodes.Suppliers)]
public sealed class SetSupplierStatusHandler(IAppDbContext db, IAuditWriter audit) : IHandler<SetSupplierStatusCommand, Result>
{
    public async Task<Result> HandleAsync(SetSupplierStatusCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var supplier = await db.Set<Supplier>().SingleOrDefaultAsync(s => s.Id == request.Id, cancellationToken);
        if (supplier is null)
        {
            return Error.NotFound("MST-1", "Errors.Suppliers.NotFound");
        }

        if (request.Active)
        {
            supplier.Activate();
        }
        else
        {
            supplier.Deactivate();
        }

        audit.Record(request.Active ? "Supplier.Activated" : "Supplier.Deactivated", nameof(Supplier), supplier.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record GetCustomerQuery(Guid Id) : IQuery<Result<CustomerView>>;

public sealed record GetSupplierQuery(Guid Id) : IQuery<Result<SupplierView>>;

[RequiresPermission(Permissions.Customers.View)]
[RequiresModule(ModuleCodes.Customers)]
public sealed class GetCustomerHandler(IAppDbContext db) : IHandler<GetCustomerQuery, Result<CustomerView>>
{
    public async Task<Result<CustomerView>> HandleAsync(GetCustomerQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var c = await db.Set<Customer>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.Id, cancellationToken);
        return c is null
            ? Error.NotFound("MST-1", "Errors.Customers.NotFound")
            : new CustomerView(c.Id, c.Code, c.Name, c.NameAr, c.CustomerType, c.TaxNumber, c.Phone, c.Email, c.AddressLine, c.City, c.CreditLimit?.Amount, c.PaymentTermDays, c.Status, c.Notes);
    }
}

[RequiresPermission(Permissions.Suppliers.View)]
[RequiresModule(ModuleCodes.Suppliers)]
public sealed class GetSupplierHandler(IAppDbContext db) : IHandler<GetSupplierQuery, Result<SupplierView>>
{
    public async Task<Result<SupplierView>> HandleAsync(GetSupplierQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var s = await db.Set<Supplier>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.Id, cancellationToken);
        return s is null
            ? Error.NotFound("MST-1", "Errors.Suppliers.NotFound")
            : new SupplierView(s.Id, s.Code, s.Name, s.NameAr, s.TaxNumber, s.Phone, s.Email, s.AddressLine, s.City, s.PaymentTermDays, s.BankDetails, s.Status, s.Notes);
    }
}
