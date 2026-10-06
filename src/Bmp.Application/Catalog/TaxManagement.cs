using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Catalog;

public sealed record ListTaxesQuery : IQuery<Result<IReadOnlyList<TaxView>>>;

/// <param name="CurrentRate">The rate in force today (TAX-7); null if none has started yet.</param>
public sealed record TaxView(
    Guid Id, string Code, string Name, string? NameAr, TaxType TaxType, bool IsLinked, RecordStatus Status,
    decimal? CurrentRate, IReadOnlyList<TaxRateView> Rates);

public sealed record TaxRateView(decimal Rate, DateOnly EffectiveFrom, DateOnly? EffectiveTo);

public sealed record CreateTaxCommand(string Code, string Name, string? NameAr, TaxType TaxType, decimal Rate, DateOnly EffectiveFrom) : ICommand<Result<Guid>>;

/// <summary>TAX-7: a new version of a custom tax's rate.</summary>
public sealed record AddTaxRateCommand(Guid TaxId, decimal Rate, DateOnly EffectiveFrom) : ICommand<Result>;

public sealed record SetTaxStatusCommand(Guid Id, bool Active) : ICommand<Result>;

public sealed record ListExemptionReasonsQuery : IQuery<Result<IReadOnlyList<ExemptionReasonView>>>;

public sealed record ExemptionReasonView(Guid Id, string Code, string Text, string? TextAr, RecordStatus Status);

public sealed record CreateExemptionReasonCommand(string Code, string Text, string? TextAr) : ICommand<Result<Guid>>;

public sealed record SetExemptionReasonStatusCommand(Guid Id, bool Active) : ICommand<Result>;

/// <summary>What a document line copies at Issue (TAX-6).</summary>
public sealed record ResolvedTax(Guid TaxId, TaxType TaxType, decimal Rate);

/// <summary>TAX-7 / CFG-5: the rate of a tax on a given date, from the catalogue for linked taxes and from the tax's own versions otherwise.</summary>
public interface ITaxRateResolver
{
    Task<Result<ResolvedTax>> ResolveAsync(Guid taxId, DateOnly date, CancellationToken cancellationToken = default);
}

internal sealed class TaxRateResolver(IAppDbContext db) : ITaxRateResolver
{
    public async Task<Result<ResolvedTax>> ResolveAsync(Guid taxId, DateOnly date, CancellationToken cancellationToken = default)
    {
        var tax = await db.Set<Tax>().AsNoTracking().Include(t => t.Rates).SingleOrDefaultAsync(t => t.Id == taxId, cancellationToken);
        if (tax is null)
        {
            return Error.NotFound("TAX-1", "Errors.Taxes.NotFound");
        }

        var rate = tax.TaxTemplateId is { } templateId
            ? await TemplateRateOn(db, templateId, date, cancellationToken)
            : tax.CustomRateOn(date);
        return rate is null
            ? Error.BusinessRule("TAX-7", "Errors.Taxes.NoRateOnDate")
            : new ResolvedTax(tax.Id, tax.TaxType, rate.Value);
    }

    internal static Task<decimal?> TemplateRateOn(IAppDbContext db, Guid templateId, DateOnly date, CancellationToken cancellationToken) =>
        db.Set<TaxTemplateRate>().AsNoTracking()
            .Where(r => r.TaxTemplateId == templateId && r.EffectiveFrom <= date && (r.EffectiveTo == null || date < r.EffectiveTo))
            .Select(r => (decimal?)r.Rate)
            .FirstOrDefaultAsync(cancellationToken);
}

/// <summary>TAX-1: each Activity starts with the standard, zero-rated and exempt taxes of its country, linked to the catalogue (CFG-5).</summary>
internal sealed class DefaultTaxSeeder(IAppDbContext db) : IActivitySeeder
{
    public async Task SeedAsync(Activity activity, CancellationToken cancellationToken)
    {
        var templates = await db.Set<TaxTemplate>().AsNoTracking()
            .Where(t => t.CountryCode == activity.CountryCode && t.Status == CatalogStatus.Active)
            .ToListAsync(cancellationToken);

        foreach (var template in templates)
        {
            var (code, name, nameAr) = template.TaxType switch
            {
                TaxType.Standard => ("VAT-STD", "VAT Standard", "ضريبة القيمة المضافة"),
                TaxType.ZeroRated => ("VAT-ZERO", "Zero-rated", "نسبة صفرية"),
                _ => ("VAT-EXEMPT", "Exempt", "معفى"),
            };
            db.Set<Tax>().Add(Tax.CreateLinked(code, name, nameAr, template.TaxType, template.Id));
        }
    }
}

[RequiresPermission(Permissions.Taxes.View)]
[RequiresModule(ModuleCodes.Taxes)]
public sealed class ListTaxesHandler(IAppDbContext db, IClock clock) : IHandler<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>
{
    public async Task<Result<IReadOnlyList<TaxView>>> HandleAsync(ListTaxesQuery request, CancellationToken cancellationToken = default)
    {
        var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        var taxes = await db.Set<Tax>().AsNoTracking().Include(t => t.Rates).OrderBy(t => t.Code).ToListAsync(cancellationToken);
        var templateIds = taxes.Where(t => t.TaxTemplateId is not null).Select(t => t.TaxTemplateId!.Value).ToList();
        var catalogue = await db.Set<TaxTemplateRate>().AsNoTracking().Where(r => templateIds.Contains(r.TaxTemplateId)).ToListAsync(cancellationToken);

        var views = taxes.Select(t =>
        {
            var rates = t.TaxTemplateId is { } id
                ? catalogue.Where(r => r.TaxTemplateId == id).Select(r => new TaxRateView(r.Rate, r.EffectiveFrom, r.EffectiveTo))
                : t.Rates.Select(r => new TaxRateView(r.Rate, r.EffectiveFrom, r.EffectiveTo));
            var ordered = rates.OrderBy(r => r.EffectiveFrom).ToList();
            var current = ordered.Where(r => r.EffectiveFrom <= today && (r.EffectiveTo is null || today < r.EffectiveTo)).Select(r => (decimal?)r.Rate).FirstOrDefault();
            return new TaxView(t.Id, t.Code, t.Name, t.NameAr, t.TaxType, t.IsLinked, t.Status, current, ordered);
        }).ToList();
        return Result.Success<IReadOnlyList<TaxView>>(views);
    }
}

[RequiresPermission(Permissions.Taxes.Manage)]
[RequiresModule(ModuleCodes.Taxes)]
public sealed class CreateTaxHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CreateTaxCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateTaxCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invalid = BranchRules.ValidateCode(request.Code) ?? BranchRules.ValidateName(request.Name);
        if (invalid is not null)
        {
            return invalid;
        }

        var code = Branch.NormalizeCode(request.Code);
        if (await db.Set<Tax>().AnyAsync(t => t.Code == code, cancellationToken))
        {
            return Error.Conflict("TAX-1", "Errors.Taxes.CodeTaken");
        }

        var created = Tax.CreateCustom(code, request.Name, request.NameAr, request.TaxType, request.Rate, request.EffectiveFrom);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var tax = created.Value;
        db.Set<Tax>().Add(tax);
        audit.Record("Tax.Created", nameof(Tax), tax.Id.ToString(), newValues: new { tax.Code, tax.TaxType, request.Rate, request.EffectiveFrom });
        await db.SaveChangesAsync(cancellationToken);
        return tax.Id;
    }
}

[RequiresPermission(Permissions.Taxes.Manage)]
[RequiresModule(ModuleCodes.Taxes)]
public sealed class AddTaxRateHandler(IAppDbContext db, IAuditWriter audit) : IHandler<AddTaxRateCommand, Result>
{
    public async Task<Result> HandleAsync(AddTaxRateCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var tax = await db.Set<Tax>().Include(t => t.Rates).SingleOrDefaultAsync(t => t.Id == request.TaxId, cancellationToken);
        if (tax is null)
        {
            return Error.NotFound("TAX-1", "Errors.Taxes.NotFound");
        }

        var added = tax.AddRate(request.Rate, request.EffectiveFrom);
        if (added.IsFailure)
        {
            return added;
        }

        audit.Record("Tax.RateAdded", nameof(Tax), tax.Id.ToString(), newValues: new { request.Rate, request.EffectiveFrom });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>TAX-8: taxes are only ever deactivated; there is no delete.</summary>
[RequiresPermission(Permissions.Taxes.Manage)]
[RequiresModule(ModuleCodes.Taxes)]
public sealed class SetTaxStatusHandler(IAppDbContext db, IAuditWriter audit) : IHandler<SetTaxStatusCommand, Result>
{
    public async Task<Result> HandleAsync(SetTaxStatusCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var tax = await db.Set<Tax>().SingleOrDefaultAsync(t => t.Id == request.Id, cancellationToken);
        if (tax is null)
        {
            return Error.NotFound("TAX-1", "Errors.Taxes.NotFound");
        }

        if (request.Active)
        {
            tax.Activate();
        }
        else
        {
            tax.Deactivate();
        }

        audit.Record(request.Active ? "Tax.Activated" : "Tax.Deactivated", nameof(Tax), tax.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Taxes.View)]
[RequiresModule(ModuleCodes.Taxes)]
public sealed class ListExemptionReasonsHandler(IAppDbContext db) : IHandler<ListExemptionReasonsQuery, Result<IReadOnlyList<ExemptionReasonView>>>
{
    public async Task<Result<IReadOnlyList<ExemptionReasonView>>> HandleAsync(ListExemptionReasonsQuery request, CancellationToken cancellationToken = default)
    {
        var reasons = await db.Set<TaxExemptionReason>().AsNoTracking().OrderBy(r => r.Code).ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<ExemptionReasonView>>([.. reasons.Select(r => new ExemptionReasonView(r.Id, r.Code, r.Text, r.TextAr, r.Status))]);
    }
}

[RequiresPermission(Permissions.Taxes.Manage)]
[RequiresModule(ModuleCodes.Taxes)]
public sealed class CreateExemptionReasonHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CreateExemptionReasonCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateExemptionReasonCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invalid = BranchRules.ValidateCode(request.Code);
        if (invalid is null && string.IsNullOrWhiteSpace(request.Text))
        {
            invalid = Error.Validation("TAX-3", "Errors.Validation", new Dictionary<string, string[]> { ["Text"] = ["Errors.Required"] });
        }

        if (invalid is not null)
        {
            return invalid;
        }

        var code = Branch.NormalizeCode(request.Code);
        if (await db.Set<TaxExemptionReason>().AnyAsync(r => r.Code == code, cancellationToken))
        {
            return Error.Conflict("TAX-3", "Errors.Taxes.ReasonCodeTaken");
        }

        var reason = TaxExemptionReason.Create(code, request.Text, request.TextAr);
        db.Set<TaxExemptionReason>().Add(reason);
        audit.Record("TaxExemptionReason.Created", nameof(TaxExemptionReason), reason.Id.ToString(), newValues: new { reason.Code });
        await db.SaveChangesAsync(cancellationToken);
        return reason.Id;
    }
}

[RequiresPermission(Permissions.Taxes.Manage)]
[RequiresModule(ModuleCodes.Taxes)]
public sealed class SetExemptionReasonStatusHandler(IAppDbContext db, IAuditWriter audit) : IHandler<SetExemptionReasonStatusCommand, Result>
{
    public async Task<Result> HandleAsync(SetExemptionReasonStatusCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var reason = await db.Set<TaxExemptionReason>().SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (reason is null)
        {
            return Error.NotFound("TAX-3", "Errors.Taxes.ReasonNotFound");
        }

        if (request.Active)
        {
            reason.Activate();
        }
        else
        {
            reason.Deactivate();
        }

        audit.Record(request.Active ? "TaxExemptionReason.Activated" : "TaxExemptionReason.Deactivated", nameof(TaxExemptionReason), reason.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
