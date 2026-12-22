using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Hr;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Hr;

// ---- Departments and positions (HR-2) -----------------------------------------------------------------------------

public sealed record HrLookupView(Guid Id, string Code, string Name, string? NameAr, bool IsActive, int Employees);

public sealed record ListDepartmentsQuery : IQuery<Result<IReadOnlyList<HrLookupView>>>;

public sealed record CreateDepartmentCommand(string Code, string Name, string? NameAr) : ICommand<Result<Guid>>;

public sealed record UpdateDepartmentCommand(Guid Id, string Name, string? NameAr) : ICommand<Result>;

public sealed record SetDepartmentStatusCommand(Guid Id, bool Active) : ICommand<Result>;

public sealed record ListPositionsQuery : IQuery<Result<IReadOnlyList<HrLookupView>>>;

public sealed record CreatePositionCommand(string Code, string Name, string? NameAr) : ICommand<Result<Guid>>;

public sealed record UpdatePositionCommand(Guid Id, string Name, string? NameAr) : ICommand<Result>;

public sealed record SetPositionStatusCommand(Guid Id, bool Active) : ICommand<Result>;

// ---- Employees (HR-3) ---------------------------------------------------------------------------------------------

public sealed record EmployeeListItem(
    Guid Id, string Number, string Name, string? NameAr, Guid? DepartmentId, string? Department, string? DepartmentAr, string? Position, string? PositionAr,
    string? Phone, string? Email, DateOnly HireDate, EmployeeStatus Status, EmploymentType EmploymentType, string? Nationality);

public sealed record EmployeeView(
    Guid Id, string Number, EmployeeDetails Details, EmployeeStatus Status, DateOnly? TerminationDate, string? TerminationReason, decimal? EndOfServiceAmount,
    string? Department, string? DepartmentAr, string? Position, string? PositionAr, string? Manager, Guid? UserId, string? UserEmail);

public sealed record EmployeeSalaryView(decimal Basic, decimal Housing, decimal Transport, decimal Other, decimal Total);

public sealed record ListEmployeesQuery(EmployeeStatus? Status = null, Guid? DepartmentId = null, string? Search = null) : IQuery<Result<IReadOnlyList<EmployeeListItem>>>;

public sealed record GetEmployeeQuery(Guid Id) : IQuery<Result<EmployeeView>>;

public sealed record CreateEmployeeCommand(EmployeeDetails Details) : ICommand<Result<Guid>>;

public sealed record UpdateEmployeeCommand(Guid Id, EmployeeDetails Details) : ICommand<Result>;

public sealed record GetEmployeeSalaryQuery(Guid Id) : IQuery<Result<EmployeeSalaryView>>;

public sealed record SetEmployeeSalaryCommand(Guid Id, decimal Basic, decimal Housing, decimal Transport, decimal Other) : ICommand<Result>;

public sealed record TerminateEmployeeCommand(Guid Id, DateOnly Date, string? Reason) : ICommand<Result>;

public sealed record ReinstateEmployeeCommand(Guid Id) : ICommand<Result>;

public sealed record LinkEmployeeUserCommand(Guid EmployeeId, Guid? UserId) : ICommand<Result>;

public sealed record HrMemberView(Guid UserId, string FullName, string Email, Guid? EmployeeId);

public sealed record ListHrMembersQuery : IQuery<Result<IReadOnlyList<HrMemberView>>>;

public sealed record EndOfServiceView(
    Guid EmployeeId, string EmployeeName, DateOnly HireDate, DateOnly EndDate, decimal YearsOfService, decimal Gratuity, decimal UnusedLeaveDays, decimal LeavePay, decimal Total);

public sealed record GetEndOfServiceQuery(Guid EmployeeId, DateOnly? EndDate = null) : IQuery<Result<EndOfServiceView>>;

// ---- Documents (HR-6) ---------------------------------------------------------------------------------------------

public sealed record EmployeeDocumentView(
    Guid Id, Guid EmployeeId, string EmployeeName, HrDocumentType DocumentType, string? Number, DateOnly? IssueDate, DateOnly? ExpiryDate, string? Notes, int? DaysLeft);

public sealed record ListEmployeeDocumentsQuery(Guid? EmployeeId = null, int? ExpiringWithinDays = null) : IQuery<Result<IReadOnlyList<EmployeeDocumentView>>>;

public sealed record AddEmployeeDocumentCommand(Guid EmployeeId, HrDocumentType DocumentType, string? Number, DateOnly? IssueDate, DateOnly? ExpiryDate, string? Notes) : ICommand<Result<Guid>>;

public sealed record DeleteEmployeeDocumentCommand(Guid Id) : ICommand<Result>;

// ---- Settings (HR-7..9) -------------------------------------------------------------------------------------------

public sealed record HrSettingsView(
    int WeekendMask, TimeOnly ShiftStart, decimal ShiftHours, int LateGraceMinutes, decimal OvertimeRate, int DaysPerMonth,
    decimal EmployeeSocialRate, decimal EmployerSocialRate, decimal SocialInsuranceCap);

public sealed record GetHrSettingsQuery : IQuery<Result<HrSettingsView>>;

public sealed record UpdateHrSettingsCommand(HrSettingsView Settings) : ICommand<Result>;

// ---- Dashboard ----------------------------------------------------------------------------------------------------

public sealed record DepartmentHeadcount(string Name, string? NameAr, int Employees);

public sealed record HrDashboardView(
    int ActiveEmployees, int TerminatedEmployees, int NewThisMonth, int OnLeaveToday, int PendingLeaveRequests, int ExpiringDocuments,
    IReadOnlyList<DepartmentHeadcount> ByDepartment, IReadOnlyList<EmployeeDocumentView> Expiring, IReadOnlyList<string> OnLeaveNames);

public sealed record GetHrDashboardQuery : IQuery<Result<HrDashboardView>>;

internal static class HrSupport
{
    public static async Task<HrSettings> SettingsAsync(IAppDbContext db, CancellationToken cancellationToken) =>
        await db.Set<HrSettings>().AsNoTracking().SingleOrDefaultAsync(cancellationToken) ?? HrSettings.Oman();

    public static async Task<Result> SaveAsync(IAppDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Concurrency("Errors.Hr.Changed");
        }
        catch (DbUpdateException exception) when (DbErrors.IsUniqueViolation(exception))
        {
            return Error.Conflict("HR-1", "Errors.Hr.Duplicate");
        }
    }

    public static EmployeeDetails ToDetails(Employee e) => new(
        e.FullName, e.FullNameAr, e.Gender, e.DateOfBirth, e.Nationality, e.CivilId, e.PassportNumber, e.Email, e.Phone, e.Address, e.EmergencyContactName,
        e.EmergencyContactPhone, e.DepartmentId, e.PositionId, e.ManagerId, e.BranchId, e.HireDate, e.ProbationEndDate, e.EmploymentType, e.BankName,
        e.BankAccountNumber, e.Iban, e.SocialInsuranceNumber, e.SocialInsuranceApplies, e.Notes);

    /// <summary>HR-3: the next EMP-0001 style number. A clash with a parallel request is caught by the unique index.</summary>
    public static async Task<string> NextNumberAsync(IAppDbContext db, CancellationToken cancellationToken)
    {
        var numbers = await db.Set<Employee>().AsNoTracking().Select(e => e.EmployeeNumber).ToListAsync(cancellationToken);
        var highest = 0;
        foreach (var number in numbers)
        {
            if (number.StartsWith("EMP-", StringComparison.Ordinal) && int.TryParse(number.AsSpan(4), out var value) && value > highest)
            {
                highest = value;
            }
        }

        return $"EMP-{highest + 1:0000}";
    }

    public static async Task<Result> CheckReferencesAsync(IAppDbContext db, EmployeeDetails details, Guid? selfId, CancellationToken cancellationToken)
    {
        if (details.DepartmentId is { } department && !await db.Set<Department>().AnyAsync(d => d.Id == department, cancellationToken))
        {
            return Error.NotFound("HR-2", "Errors.Hr.DepartmentNotFound");
        }

        if (details.PositionId is { } position && !await db.Set<JobPosition>().AnyAsync(p => p.Id == position, cancellationToken))
        {
            return Error.NotFound("HR-2", "Errors.Hr.PositionNotFound");
        }

        if (details.ManagerId is { } manager)
        {
            if (manager == selfId)
            {
                return Error.Validation("HR-3", "Errors.Hr.OwnManager");
            }

            if (!await db.Set<Employee>().AnyAsync(e => e.Id == manager, cancellationToken))
            {
                return Error.NotFound("HR-3", "Errors.Hr.EmployeeNotFound");
            }
        }

        if (details.BranchId is { } branch && !await db.Set<Branch>().AnyAsync(b => b.Id == branch, cancellationToken))
        {
            return Error.NotFound("BRN-3", "Errors.Branches.NotFound");
        }

        return Result.Success();
    }
}

[RequiresPermission(Permissions.Employees.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ListDepartmentsHandler(IAppDbContext db) : IHandler<ListDepartmentsQuery, Result<IReadOnlyList<HrLookupView>>>
{
    public async Task<Result<IReadOnlyList<HrLookupView>>> HandleAsync(ListDepartmentsQuery request, CancellationToken cancellationToken = default)
    {
        var counts = await db.Set<Employee>().AsNoTracking().Where(e => e.DepartmentId != null && e.Status == EmployeeStatus.Active)
            .GroupBy(e => e.DepartmentId!.Value).Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Id, x => x.Count, cancellationToken);
        var rows = await db.Set<Department>().AsNoTracking().OrderBy(d => d.Code).ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<HrLookupView>>([.. rows.Select(d => new HrLookupView(d.Id, d.Code, d.Name, d.NameAr, d.IsActive, counts.GetValueOrDefault(d.Id)))]);
    }
}

[RequiresPermission(Permissions.Employees.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class CreateDepartmentHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CreateDepartmentCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateDepartmentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var department = Department.Create(request.Code, request.Name, request.NameAr);
        if (department.IsFailure)
        {
            return department.Error;
        }

        var code = department.Value.Code;
        if (await db.Set<Department>().AnyAsync(d => d.Code == code, cancellationToken))
        {
            return Error.Conflict("HR-2", "Errors.Hr.CodeTaken");
        }

        db.Set<Department>().Add(department.Value);
        audit.Record("Department.Created", nameof(Department), department.Value.Id.ToString(), newValues: new { code });
        var saved = await HrSupport.SaveAsync(db, cancellationToken);
        return saved.IsFailure ? saved.Error : department.Value.Id;
    }
}

[RequiresPermission(Permissions.Employees.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class UpdateDepartmentHandler(IAppDbContext db, IAuditWriter audit) : IHandler<UpdateDepartmentCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateDepartmentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var department = await db.Set<Department>().SingleOrDefaultAsync(d => d.Id == request.Id, cancellationToken);
        if (department is null)
        {
            return Error.NotFound("HR-2", "Errors.Hr.DepartmentNotFound");
        }

        var updated = department.Update(request.Name, request.NameAr);
        if (updated.IsFailure)
        {
            return updated;
        }

        audit.Record("Department.Updated", nameof(Department), request.Id.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Employees.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class SetDepartmentStatusHandler(IAppDbContext db, IAuditWriter audit) : IHandler<SetDepartmentStatusCommand, Result>
{
    public async Task<Result> HandleAsync(SetDepartmentStatusCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var department = await db.Set<Department>().SingleOrDefaultAsync(d => d.Id == request.Id, cancellationToken);
        if (department is null)
        {
            return Error.NotFound("HR-2", "Errors.Hr.DepartmentNotFound");
        }

        department.SetActive(request.Active);
        audit.Record(request.Active ? "Department.Activated" : "Department.Deactivated", nameof(Department), request.Id.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Employees.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ListPositionsHandler(IAppDbContext db) : IHandler<ListPositionsQuery, Result<IReadOnlyList<HrLookupView>>>
{
    public async Task<Result<IReadOnlyList<HrLookupView>>> HandleAsync(ListPositionsQuery request, CancellationToken cancellationToken = default)
    {
        var counts = await db.Set<Employee>().AsNoTracking().Where(e => e.PositionId != null && e.Status == EmployeeStatus.Active)
            .GroupBy(e => e.PositionId!.Value).Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Id, x => x.Count, cancellationToken);
        var rows = await db.Set<JobPosition>().AsNoTracking().OrderBy(p => p.Code).ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<HrLookupView>>([.. rows.Select(p => new HrLookupView(p.Id, p.Code, p.Name, p.NameAr, p.IsActive, counts.GetValueOrDefault(p.Id)))]);
    }
}

[RequiresPermission(Permissions.Employees.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class CreatePositionHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CreatePositionCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreatePositionCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var position = JobPosition.Create(request.Code, request.Name, request.NameAr);
        if (position.IsFailure)
        {
            return position.Error;
        }

        var code = position.Value.Code;
        if (await db.Set<JobPosition>().AnyAsync(p => p.Code == code, cancellationToken))
        {
            return Error.Conflict("HR-2", "Errors.Hr.CodeTaken");
        }

        db.Set<JobPosition>().Add(position.Value);
        audit.Record("JobPosition.Created", nameof(JobPosition), position.Value.Id.ToString(), newValues: new { code });
        var saved = await HrSupport.SaveAsync(db, cancellationToken);
        return saved.IsFailure ? saved.Error : position.Value.Id;
    }
}

[RequiresPermission(Permissions.Employees.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class UpdatePositionHandler(IAppDbContext db, IAuditWriter audit) : IHandler<UpdatePositionCommand, Result>
{
    public async Task<Result> HandleAsync(UpdatePositionCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var position = await db.Set<JobPosition>().SingleOrDefaultAsync(p => p.Id == request.Id, cancellationToken);
        if (position is null)
        {
            return Error.NotFound("HR-2", "Errors.Hr.PositionNotFound");
        }

        var updated = position.Update(request.Name, request.NameAr);
        if (updated.IsFailure)
        {
            return updated;
        }

        audit.Record("JobPosition.Updated", nameof(JobPosition), request.Id.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Employees.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class SetPositionStatusHandler(IAppDbContext db, IAuditWriter audit) : IHandler<SetPositionStatusCommand, Result>
{
    public async Task<Result> HandleAsync(SetPositionStatusCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var position = await db.Set<JobPosition>().SingleOrDefaultAsync(p => p.Id == request.Id, cancellationToken);
        if (position is null)
        {
            return Error.NotFound("HR-2", "Errors.Hr.PositionNotFound");
        }

        position.SetActive(request.Active);
        audit.Record(request.Active ? "JobPosition.Activated" : "JobPosition.Deactivated", nameof(JobPosition), request.Id.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Employees.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ListEmployeesHandler(IAppDbContext db) : IHandler<ListEmployeesQuery, Result<IReadOnlyList<EmployeeListItem>>>
{
    public async Task<Result<IReadOnlyList<EmployeeListItem>>> HandleAsync(ListEmployeesQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var query = db.Set<Employee>().AsNoTracking().AsQueryable();
        if (request.Status is { } status)
        {
            query = query.Where(e => e.Status == status);
        }

        if (request.DepartmentId is { } department)
        {
            query = query.Where(e => e.DepartmentId == department);
        }

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim();
            query = query.Where(e => e.FullName.Contains(term) || (e.FullNameAr != null && e.FullNameAr.Contains(term)) || e.EmployeeNumber.Contains(term)
                || (e.Phone != null && e.Phone.Contains(term)) || (e.CivilId != null && e.CivilId.Contains(term)));
        }

        var rows = await query.OrderBy(e => e.EmployeeNumber).ToListAsync(cancellationToken);
        var departments = await db.Set<Department>().AsNoTracking().ToDictionaryAsync(d => d.Id, cancellationToken);
        var positions = await db.Set<JobPosition>().AsNoTracking().ToDictionaryAsync(p => p.Id, cancellationToken);
        return Result.Success<IReadOnlyList<EmployeeListItem>>(
        [
            .. rows.Select(e =>
            {
                departments.TryGetValue(e.DepartmentId ?? Guid.Empty, out var d);
                positions.TryGetValue(e.PositionId ?? Guid.Empty, out var p);
                return new EmployeeListItem(
                    e.Id, e.EmployeeNumber, e.FullName, e.FullNameAr, e.DepartmentId, d?.Name, d?.NameAr, p?.Name, p?.NameAr, e.Phone, e.Email, e.HireDate, e.Status, e.EmploymentType, e.Nationality);
            }),
        ]);
    }
}

[RequiresPermission(Permissions.Employees.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class GetEmployeeHandler(IAppDbContext db, IUserDirectory directory) : IHandler<GetEmployeeQuery, Result<EmployeeView>>
{
    public async Task<Result<EmployeeView>> HandleAsync(GetEmployeeQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var e = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.Id, cancellationToken);
        if (e is null)
        {
            return Error.NotFound("HR-3", "Errors.Hr.EmployeeNotFound");
        }

        var department = e.DepartmentId is { } d ? await db.Set<Department>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == d, cancellationToken) : null;
        var position = e.PositionId is { } p ? await db.Set<JobPosition>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == p, cancellationToken) : null;
        var manager = e.ManagerId is { } m ? await db.Set<Employee>().AsNoTracking().Where(x => x.Id == m).Select(x => x.FullName).SingleOrDefaultAsync(cancellationToken) : null;
        string? email = null;
        if (e.UserId is { } user)
        {
            var users = await directory.GetAsync([user], cancellationToken);
            email = users.TryGetValue(user, out var info) ? info.Email : null;
        }

        return new EmployeeView(
            e.Id, e.EmployeeNumber, HrSupport.ToDetails(e), e.Status, e.TerminationDate, e.TerminationReason, e.EndOfServiceAmount?.Amount,
            department?.Name, department?.NameAr, position?.Name, position?.NameAr, manager, e.UserId, email);
    }
}

[RequiresPermission(Permissions.Employees.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class CreateEmployeeHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CreateEmployeeCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateEmployeeCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var references = await HrSupport.CheckReferencesAsync(db, request.Details, null, cancellationToken);
        if (references.IsFailure)
        {
            return references.Error;
        }

        var employee = Employee.Create(await HrSupport.NextNumberAsync(db, cancellationToken), request.Details);
        if (employee.IsFailure)
        {
            return employee.Error;
        }

        db.Set<Employee>().Add(employee.Value);
        audit.Record("Employee.Created", nameof(Employee), employee.Value.Id.ToString(), newValues: new { employee.Value.EmployeeNumber });
        var saved = await HrSupport.SaveAsync(db, cancellationToken);
        return saved.IsFailure ? saved.Error : employee.Value.Id;
    }
}

[RequiresPermission(Permissions.Employees.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class UpdateEmployeeHandler(IAppDbContext db, IAuditWriter audit) : IHandler<UpdateEmployeeCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateEmployeeCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var employee = await db.Set<Employee>().SingleOrDefaultAsync(e => e.Id == request.Id, cancellationToken);
        if (employee is null)
        {
            return Error.NotFound("HR-3", "Errors.Hr.EmployeeNotFound");
        }

        var references = await HrSupport.CheckReferencesAsync(db, request.Details, employee.Id, cancellationToken);
        if (references.IsFailure)
        {
            return references;
        }

        var updated = employee.Update(request.Details);
        if (updated.IsFailure)
        {
            return updated;
        }

        audit.Record("Employee.Updated", nameof(Employee), request.Id.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Payroll.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class GetEmployeeSalaryHandler(IAppDbContext db) : IHandler<GetEmployeeSalaryQuery, Result<EmployeeSalaryView>>
{
    public async Task<Result<EmployeeSalaryView>> HandleAsync(GetEmployeeSalaryQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var e = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.Id, cancellationToken);
        return e is null
            ? Error.NotFound("HR-3", "Errors.Hr.EmployeeNotFound")
            : new EmployeeSalaryView(e.BasicSalary.Amount, e.HousingAllowance.Amount, e.TransportAllowance.Amount, e.OtherAllowance.Amount, e.FixedPay.Amount);
    }
}

[RequiresPermission(Permissions.Payroll.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class SetEmployeeSalaryHandler(IAppDbContext db, IAuditWriter audit) : IHandler<SetEmployeeSalaryCommand, Result>
{
    public async Task<Result> HandleAsync(SetEmployeeSalaryCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var employee = await db.Set<Employee>().SingleOrDefaultAsync(e => e.Id == request.Id, cancellationToken);
        if (employee is null)
        {
            return Error.NotFound("HR-3", "Errors.Hr.EmployeeNotFound");
        }

        var set = employee.SetSalary(Money.Of(request.Basic), Money.Of(request.Housing), Money.Of(request.Transport), Money.Of(request.Other));
        if (set.IsFailure)
        {
            return set;
        }

        audit.Record("Employee.SalaryChanged", nameof(Employee), request.Id.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Payroll.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class GetEndOfServiceHandler(IAppDbContext db, ITenantContext tenant, IClock clock) : IHandler<GetEndOfServiceQuery, Result<EndOfServiceView>>
{
    public async Task<Result<EndOfServiceView>> HandleAsync(GetEndOfServiceQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var employee = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.Id == request.EmployeeId, cancellationToken);
        if (employee is null)
        {
            return Error.NotFound("HR-3", "Errors.Hr.EmployeeNotFound");
        }

        var end = request.EndDate ?? employee.TerminationDate ?? await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var figures = await EndOfServiceSupport.CalculateAsync(db, employee, end, cancellationToken);
        return new EndOfServiceView(employee.Id, employee.FullName, employee.HireDate, end, figures.YearsOfService, figures.Gratuity.Amount, figures.UnusedLeaveDays, figures.LeavePay.Amount, figures.Total.Amount);
    }
}

internal static class EndOfServiceSupport
{
    /// <summary>HR-24: gratuity plus the unused annual leave of the year of leaving.</summary>
    public static async Task<EndOfServiceFigures> CalculateAsync(IAppDbContext db, Employee employee, DateOnly end, CancellationToken cancellationToken)
    {
        var settings = await HrSupport.SettingsAsync(db, cancellationToken);
        var annual = await db.Set<LeaveType>().AsNoTracking().Where(t => t.Kind == LeaveKind.Annual).Select(t => new { t.Id, t.DaysPerYear }).FirstOrDefaultAsync(cancellationToken);
        var unused = 0m;
        if (annual is not null)
        {
            var balance = await db.Set<LeaveBalance>().AsNoTracking().Where(b => b.EmployeeId == employee.Id && b.LeaveTypeId == annual.Id && b.Year == end.Year)
                .Select(b => new { b.Entitled, b.CarriedOver, b.Used }).SingleOrDefaultAsync(cancellationToken);
            unused = balance is null ? annual.DaysPerYear : balance.Entitled + balance.CarriedOver - balance.Used;
        }

        return EndOfService.Calculate(employee.HireDate, end, employee.BasicSalary, employee.FixedPay, unused, settings.DaysPerMonth);
    }
}

[RequiresPermission(Permissions.Employees.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class TerminateEmployeeHandler(IAppDbContext db, IAuditWriter audit) : IHandler<TerminateEmployeeCommand, Result>
{
    public async Task<Result> HandleAsync(TerminateEmployeeCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var employee = await db.Set<Employee>().SingleOrDefaultAsync(e => e.Id == request.Id, cancellationToken);
        if (employee is null)
        {
            return Error.NotFound("HR-3", "Errors.Hr.EmployeeNotFound");
        }

        var figures = await EndOfServiceSupport.CalculateAsync(db, employee, request.Date, cancellationToken);
        var terminated = employee.Terminate(request.Date, request.Reason, figures.Total);
        if (terminated.IsFailure)
        {
            return terminated;
        }

        audit.Record("Employee.Terminated", nameof(Employee), request.Id.ToString(), reason: request.Reason);
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Employees.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ReinstateEmployeeHandler(IAppDbContext db, IAuditWriter audit) : IHandler<ReinstateEmployeeCommand, Result>
{
    public async Task<Result> HandleAsync(ReinstateEmployeeCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var employee = await db.Set<Employee>().SingleOrDefaultAsync(e => e.Id == request.Id, cancellationToken);
        if (employee is null)
        {
            return Error.NotFound("HR-3", "Errors.Hr.EmployeeNotFound");
        }

        var reinstated = employee.Reinstate();
        if (reinstated.IsFailure)
        {
            return reinstated;
        }

        audit.Record("Employee.Reinstated", nameof(Employee), request.Id.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Employees.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class LinkEmployeeUserHandler(IAppDbContext db, IAuditWriter audit) : IHandler<LinkEmployeeUserCommand, Result>
{
    public async Task<Result> HandleAsync(LinkEmployeeUserCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var employee = await db.Set<Employee>().SingleOrDefaultAsync(e => e.Id == request.EmployeeId, cancellationToken);
        if (employee is null)
        {
            return Error.NotFound("HR-3", "Errors.Hr.EmployeeNotFound");
        }

        if (request.UserId is { } userId)
        {
            if (!await db.Set<ActivityMembership>().AnyAsync(m => m.UserId == userId && m.Status == MembershipStatus.Active, cancellationToken))
            {
                return Error.NotFound("HR-10", "Errors.Hr.UserNotMember");
            }

            if (await db.Set<Employee>().AnyAsync(e => e.UserId == userId && e.Id != request.EmployeeId, cancellationToken))
            {
                return Error.Conflict("HR-10", "Errors.Hr.UserAlreadyLinked");
            }
        }

        employee.LinkUser(request.UserId);
        audit.Record(request.UserId is null ? "Employee.UserUnlinked" : "Employee.UserLinked", nameof(Employee), request.EmployeeId.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Employees.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ListHrMembersHandler(IAppDbContext db, IUserDirectory directory) : IHandler<ListHrMembersQuery, Result<IReadOnlyList<HrMemberView>>>
{
    public async Task<Result<IReadOnlyList<HrMemberView>>> HandleAsync(ListHrMembersQuery request, CancellationToken cancellationToken = default)
    {
        var userIds = await db.Set<ActivityMembership>().AsNoTracking().Where(m => m.Status == MembershipStatus.Active).Select(m => m.UserId).ToListAsync(cancellationToken);
        var linked = await db.Set<Employee>().AsNoTracking().Where(e => e.UserId != null).ToDictionaryAsync(e => e.UserId!.Value, e => e.Id, cancellationToken);
        var users = await directory.GetAsync(userIds, cancellationToken);
        return Result.Success<IReadOnlyList<HrMemberView>>(
        [
            .. userIds.Where(users.ContainsKey).Select(id => new HrMemberView(id, users[id].FullName, users[id].Email, linked.TryGetValue(id, out var employee) ? employee : null))
                .OrderBy(m => m.FullName, StringComparer.CurrentCultureIgnoreCase),
        ]);
    }
}

[RequiresPermission(Permissions.Employees.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ListEmployeeDocumentsHandler(IAppDbContext db, ITenantContext tenant, IClock clock) : IHandler<ListEmployeeDocumentsQuery, Result<IReadOnlyList<EmployeeDocumentView>>>
{
    public async Task<Result<IReadOnlyList<EmployeeDocumentView>>> HandleAsync(ListEmployeeDocumentsQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var today = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        return Result.Success(await DocumentViews.LoadAsync(db, today, request.EmployeeId, request.ExpiringWithinDays, cancellationToken));
    }
}

internal static class DocumentViews
{
    public static async Task<IReadOnlyList<EmployeeDocumentView>> LoadAsync(IAppDbContext db, DateOnly today, Guid? employeeId, int? expiringWithinDays, CancellationToken cancellationToken)
    {
        var query = db.Set<EmployeeDocument>().AsNoTracking().AsQueryable();
        if (employeeId is { } id)
        {
            query = query.Where(d => d.EmployeeId == id);
        }

        if (expiringWithinDays is { } days)
        {
            var limit = today.AddDays(days);
            query = query.Where(d => d.ExpiryDate != null && d.ExpiryDate <= limit);
        }

        var rows = await query.OrderBy(d => d.ExpiryDate == null).ThenBy(d => d.ExpiryDate).ToListAsync(cancellationToken);
        var ids = rows.Select(d => d.EmployeeId).Distinct().ToList();
        var names = await db.Set<Employee>().AsNoTracking().Where(e => ids.Contains(e.Id) && (expiringWithinDays == null || e.Status == EmployeeStatus.Active))
            .ToDictionaryAsync(e => e.Id, e => e.FullName, cancellationToken);
        return
        [
            .. rows.Where(d => names.ContainsKey(d.EmployeeId)).Select(d => new EmployeeDocumentView(
                d.Id, d.EmployeeId, names[d.EmployeeId], d.DocumentType, d.Number, d.IssueDate, d.ExpiryDate, d.Notes,
                d.ExpiryDate is { } expiry ? expiry.DayNumber - today.DayNumber : null)),
        ];
    }
}

[RequiresPermission(Permissions.Employees.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class AddEmployeeDocumentHandler(IAppDbContext db, IAuditWriter audit) : IHandler<AddEmployeeDocumentCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(AddEmployeeDocumentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await db.Set<Employee>().AnyAsync(e => e.Id == request.EmployeeId, cancellationToken))
        {
            return Error.NotFound("HR-3", "Errors.Hr.EmployeeNotFound");
        }

        var document = EmployeeDocument.Create(request.EmployeeId, request.DocumentType, request.Number, request.IssueDate, request.ExpiryDate, request.Notes);
        if (document.IsFailure)
        {
            return document.Error;
        }

        db.Set<EmployeeDocument>().Add(document.Value);
        audit.Record("EmployeeDocument.Added", nameof(EmployeeDocument), document.Value.Id.ToString(), newValues: new { request.DocumentType });
        var saved = await HrSupport.SaveAsync(db, cancellationToken);
        return saved.IsFailure ? saved.Error : document.Value.Id;
    }
}

[RequiresPermission(Permissions.Employees.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class DeleteEmployeeDocumentHandler(IAppDbContext db, IAuditWriter audit) : IHandler<DeleteEmployeeDocumentCommand, Result>
{
    public async Task<Result> HandleAsync(DeleteEmployeeDocumentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var document = await db.Set<EmployeeDocument>().SingleOrDefaultAsync(d => d.Id == request.Id, cancellationToken);
        if (document is null)
        {
            return Error.NotFound("HR-6", "Errors.Hr.DocumentNotFound");
        }

        db.Set<EmployeeDocument>().Remove(document);
        audit.Record("EmployeeDocument.Deleted", nameof(EmployeeDocument), request.Id.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Employees.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class GetHrSettingsHandler(IAppDbContext db) : IHandler<GetHrSettingsQuery, Result<HrSettingsView>>
{
    public async Task<Result<HrSettingsView>> HandleAsync(GetHrSettingsQuery request, CancellationToken cancellationToken = default) =>
        ToView(await HrSupport.SettingsAsync(db, cancellationToken));

    internal static HrSettingsView ToView(HrSettings s) => new(
        s.WeekendMask, s.ShiftStart, s.ShiftHours, s.LateGraceMinutes, s.OvertimeRate, s.DaysPerMonth, s.EmployeeSocialRate, s.EmployerSocialRate, s.SocialInsuranceCap.Amount);
}

[RequiresPermission(Permissions.Payroll.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class UpdateHrSettingsHandler(IAppDbContext db, IAuditWriter audit) : IHandler<UpdateHrSettingsCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateHrSettingsCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var s = request.Settings;
        var row = await db.Set<HrSettings>().SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            row = HrSettings.Oman();
            db.Set<HrSettings>().Add(row);
        }

        var updated = row.Update(s.WeekendMask, s.ShiftStart, s.ShiftHours, s.LateGraceMinutes, s.OvertimeRate, s.DaysPerMonth, s.EmployeeSocialRate, s.EmployerSocialRate, Money.Of(s.SocialInsuranceCap));
        if (updated.IsFailure)
        {
            db.DiscardChanges();
            return updated;
        }

        audit.Record("HrSettings.Updated", nameof(HrSettings), row.Id.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Employees.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class GetHrDashboardHandler(IAppDbContext db, ITenantContext tenant, IClock clock) : IHandler<GetHrDashboardQuery, Result<HrDashboardView>>
{
    public async Task<Result<HrDashboardView>> HandleAsync(GetHrDashboardQuery request, CancellationToken cancellationToken = default)
    {
        var today = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var employees = db.Set<Employee>().AsNoTracking();
        var active = await employees.CountAsync(e => e.Status == EmployeeStatus.Active, cancellationToken);
        var terminated = await employees.CountAsync(e => e.Status == EmployeeStatus.Terminated, cancellationToken);
        var joined = await employees.CountAsync(e => e.Status == EmployeeStatus.Active && e.HireDate >= monthStart, cancellationToken);
        var pending = await db.Set<LeaveRequest>().AsNoTracking().CountAsync(r => r.Status == LeaveRequestStatus.Pending, cancellationToken);

        var onLeave = await (from r in db.Set<LeaveRequest>().AsNoTracking()
                             where r.Status == LeaveRequestStatus.Approved && r.StartDate <= today && r.EndDate >= today
                             join e in db.Set<Employee>().AsNoTracking() on r.EmployeeId equals e.Id
                             select e.FullName).Distinct().ToListAsync(cancellationToken);

        var expiring = await DocumentViews.LoadAsync(db, today, null, 60, cancellationToken);

        var departments = await db.Set<Department>().AsNoTracking().ToListAsync(cancellationToken);
        var counts = await employees.Where(e => e.Status == EmployeeStatus.Active && e.DepartmentId != null)
            .GroupBy(e => e.DepartmentId!.Value).Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Id, x => x.Count, cancellationToken);
        var byDepartment = departments.Where(d => counts.ContainsKey(d.Id)).OrderByDescending(d => counts[d.Id]).Select(d => new DepartmentHeadcount(d.Name, d.NameAr, counts[d.Id])).ToList();

        return new HrDashboardView(active, terminated, joined, onLeave.Count, pending, expiring.Count, byDepartment, [.. expiring.Take(8)], onLeave);
    }
}
