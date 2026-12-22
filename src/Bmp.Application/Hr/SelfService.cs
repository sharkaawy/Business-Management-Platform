using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Hr;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Hr;

// HR-10: an employee linked to a sign-in account sees and asks for their own things, and nothing else.

public sealed record MyHrView(
    bool Linked, Guid? EmployeeId, string? Number, string? Name, string? NameAr, string? Department, string? DepartmentAr, string? Position, string? PositionAr, DateOnly? HireDate,
    int Year, IReadOnlyList<LeaveBalanceView> Balances, IReadOnlyList<LeaveTypeView> LeaveTypes);

public sealed record GetMyHrQuery : IQuery<Result<MyHrView>>;

public sealed record ListMyLeaveRequestsQuery : IQuery<Result<IReadOnlyList<LeaveRequestView>>>;

public sealed record RequestMyLeaveCommand(Guid LeaveTypeId, DateOnly StartDate, DateOnly EndDate, string? Reason) : ICommand<Result<Guid>>;

public sealed record CancelMyLeaveCommand(Guid Id) : ICommand<Result>;

public sealed record MyPayslipItem(Guid RunId, int Year, int Month, PayrollRunStatus Status, decimal Gross, decimal Deductions, decimal Net);

public sealed record ListMyPayslipsQuery : IQuery<Result<IReadOnlyList<MyPayslipItem>>>;

public sealed record GetMyPayslipQuery(Guid RunId) : IQuery<Result<PayslipView>>;

internal static class SelfServiceSupport
{
    public static Task<Employee?> MineAsync(IAppDbContext db, ICurrentUser user, CancellationToken cancellationToken) =>
        db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.UserId == user.UserId, cancellationToken);

    public static Error NotLinked => Error.NotFound("HR-10", "Errors.Hr.NotLinked");
}

[AnyAuthenticatedMember]
[RequiresModule(ModuleCodes.Hr)]
public sealed class GetMyHrHandler(IAppDbContext db, ICurrentUser user, ITenantContext tenant, IClock clock) : IHandler<GetMyHrQuery, Result<MyHrView>>
{
    public async Task<Result<MyHrView>> HandleAsync(GetMyHrQuery request, CancellationToken cancellationToken = default)
    {
        var year = (await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken)).Year;
        var employee = await SelfServiceSupport.MineAsync(db, user, cancellationToken);
        if (employee is null)
        {
            return new MyHrView(false, null, null, null, null, null, null, null, null, null, year, [], []);
        }

        var department = employee.DepartmentId is { } d ? await db.Set<Department>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == d, cancellationToken) : null;
        var position = employee.PositionId is { } p ? await db.Set<JobPosition>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == p, cancellationToken) : null;
        var balances = await Balances.ForEmployeeAsync(db, employee.Id, year, cancellationToken);
        var types = await db.Set<LeaveType>().AsNoTracking().Where(t => t.Status == RecordStatus.Active).OrderBy(t => t.Kind).ThenBy(t => t.Code).ToListAsync(cancellationToken);
        return new MyHrView(
            true, employee.Id, employee.EmployeeNumber, employee.FullName, employee.FullNameAr, department?.Name, department?.NameAr, position?.Name, position?.NameAr, employee.HireDate,
            year, balances, [.. types.Select(LeaveTypeViews.From)]);
    }
}

[AnyAuthenticatedMember]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ListMyLeaveRequestsHandler(IAppDbContext db, ICurrentUser user) : IHandler<ListMyLeaveRequestsQuery, Result<IReadOnlyList<LeaveRequestView>>>
{
    public async Task<Result<IReadOnlyList<LeaveRequestView>>> HandleAsync(ListMyLeaveRequestsQuery request, CancellationToken cancellationToken = default)
    {
        var employee = await SelfServiceSupport.MineAsync(db, user, cancellationToken);
        if (employee is null)
        {
            return SelfServiceSupport.NotLinked;
        }

        var id = employee.Id;
        return Result.Success(await LeaveSupport.ViewsAsync(db, db.Set<LeaveRequest>().AsNoTracking().Where(r => r.EmployeeId == id), cancellationToken));
    }
}

[AnyAuthenticatedMember]
[RequiresModule(ModuleCodes.Hr)]
public sealed class RequestMyLeaveHandler(IAppDbContext db, IAuditWriter audit, ICurrentUser user) : IHandler<RequestMyLeaveCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(RequestMyLeaveCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var employee = await SelfServiceSupport.MineAsync(db, user, cancellationToken);
        return employee is null
            ? SelfServiceSupport.NotLinked
            : await LeaveSupport.CreateAsync(db, audit, employee.Id, request.LeaveTypeId, request.StartDate, request.EndDate, request.Reason, cancellationToken);
    }
}

[AnyAuthenticatedMember]
[RequiresModule(ModuleCodes.Hr)]
public sealed class CancelMyLeaveHandler(IAppDbContext db, IAuditWriter audit, ITenantContext tenant, IClock clock, ICurrentUser user) : IHandler<CancelMyLeaveCommand, Result>
{
    public async Task<Result> HandleAsync(CancelMyLeaveCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var employee = await SelfServiceSupport.MineAsync(db, user, cancellationToken);
        if (employee is null)
        {
            return SelfServiceSupport.NotLinked;
        }

        var mine = employee.Id;
        var leave = await db.Set<LeaveRequest>().SingleOrDefaultAsync(r => r.Id == request.Id && r.EmployeeId == mine, cancellationToken);
        return leave is null
            ? Error.NotFound("HR-13", "Errors.Hr.LeaveNotFound")
            : await LeaveSupport.CancelAsync(db, audit, tenant, clock, user, leave, cancellationToken);
    }
}

[AnyAuthenticatedMember]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ListMyPayslipsHandler(IAppDbContext db, ICurrentUser user) : IHandler<ListMyPayslipsQuery, Result<IReadOnlyList<MyPayslipItem>>>
{
    public async Task<Result<IReadOnlyList<MyPayslipItem>>> HandleAsync(ListMyPayslipsQuery request, CancellationToken cancellationToken = default)
    {
        var employee = await SelfServiceSupport.MineAsync(db, user, cancellationToken);
        if (employee is null)
        {
            return SelfServiceSupport.NotLinked;
        }

        var id = employee.Id;
        var rows = await (from run in db.Set<PayrollRun>().AsNoTracking()
                          where run.Status != PayrollRunStatus.Draft
                          from line in run.Lines
                          where line.EmployeeId == id
                          orderby run.Year descending, run.Month descending
                          select new { run.Id, run.Year, run.Month, run.Status, line.Gross, line.Deductions, line.Net }).ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<MyPayslipItem>>([.. rows.Select(r => new MyPayslipItem(r.Id, r.Year, r.Month, r.Status, r.Gross.Amount, r.Deductions.Amount, r.Net.Amount))]);
    }
}

[AnyAuthenticatedMember]
[RequiresModule(ModuleCodes.Hr)]
public sealed class GetMyPayslipHandler(IAppDbContext db, ICurrentUser user, ITenantContext tenant) : IHandler<GetMyPayslipQuery, Result<PayslipView>>
{
    public async Task<Result<PayslipView>> HandleAsync(GetMyPayslipQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var employee = await SelfServiceSupport.MineAsync(db, user, cancellationToken);
        return employee is null
            ? SelfServiceSupport.NotLinked
            : await Payslips.LoadAsync(db, tenant, request.RunId, employee.Id, mustBeApproved: true, cancellationToken);
    }
}
