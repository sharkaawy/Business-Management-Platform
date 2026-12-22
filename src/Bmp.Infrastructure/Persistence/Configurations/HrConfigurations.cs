using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Hr;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Bmp.Infrastructure.Persistence.Configurations;

internal sealed class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> builder)
    {
        builder.ToTable("Department", Schemas.Hr);
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Name).HasMaxLength(100);
        builder.Property(x => x.NameAr).HasMaxLength(100);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
        builder.Ignore(x => x.IsActive);
        builder.HasIndex(x => new { x.ActivityId, x.Code }).IsUnique();
    }
}

internal sealed class JobPositionConfiguration : IEntityTypeConfiguration<JobPosition>
{
    public void Configure(EntityTypeBuilder<JobPosition> builder)
    {
        builder.ToTable("JobPosition", Schemas.Hr);
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Name).HasMaxLength(100);
        builder.Property(x => x.NameAr).HasMaxLength(100);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
        builder.Ignore(x => x.IsActive);
        builder.HasIndex(x => new { x.ActivityId, x.Code }).IsUnique();
    }
}

internal sealed class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> builder)
    {
        builder.ToTable("Employee", Schemas.Hr, t =>
        {
            t.HasCheckConstraint("CK_Employee_Salary", "[BasicSalary] >= 0 AND [HousingAllowance] >= 0 AND [TransportAllowance] >= 0 AND [OtherAllowance] >= 0");
            t.HasCheckConstraint("CK_Employee_Termination", "([Status] = 'Terminated' AND [TerminationDate] IS NOT NULL) OR ([Status] = 'Active' AND [TerminationDate] IS NULL)");
        });
        builder.Property(x => x.EmployeeNumber).HasMaxLength(20);
        builder.Property(x => x.FullName).HasMaxLength(150);
        builder.Property(x => x.FullNameAr).HasMaxLength(150);
        builder.Property(x => x.Gender).HasConversion<string>().HasMaxLength(10);
        builder.Property(x => x.Nationality).HasColumnType("char(2)");
        builder.Property(x => x.CivilId).HasMaxLength(30);
        builder.Property(x => x.PassportNumber).HasMaxLength(30);
        builder.Property(x => x.Email).HasMaxLength(150);
        builder.Property(x => x.Phone).HasMaxLength(30);
        builder.Property(x => x.Address).HasMaxLength(250);
        builder.Property(x => x.EmergencyContactName).HasMaxLength(100);
        builder.Property(x => x.EmergencyContactPhone).HasMaxLength(30);
        builder.Property(x => x.EmploymentType).HasConversion<string>().HasMaxLength(15);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
        builder.Property(x => x.TerminationReason).HasMaxLength(500);
        builder.Property(x => x.BankName).HasMaxLength(100);
        builder.Property(x => x.BankAccountNumber).HasMaxLength(50);
        builder.Property(x => x.Iban).HasMaxLength(34);
        builder.Property(x => x.SocialInsuranceNumber).HasMaxLength(30);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Ignore(x => x.IsActive);
        builder.Ignore(x => x.FixedPay);

        builder.HasIndex(x => new { x.ActivityId, x.EmployeeNumber }).IsUnique();
        builder.HasIndex(x => new { x.ActivityId, x.UserId }).IsUnique().HasFilter("[UserId] IS NOT NULL");
        builder.HasIndex(x => new { x.ActivityId, x.Status });
        builder.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId);
        builder.HasOne<JobPosition>().WithMany().HasForeignKey(x => x.PositionId);
        builder.HasOne<Employee>().WithMany().HasForeignKey(x => x.ManagerId);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
    }
}

internal sealed class EmployeeDocumentConfiguration : IEntityTypeConfiguration<EmployeeDocument>
{
    public void Configure(EntityTypeBuilder<EmployeeDocument> builder)
    {
        builder.ToTable("EmployeeDocument", Schemas.Hr);
        builder.Property(x => x.DocumentType).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Number).HasMaxLength(50);
        builder.Property(x => x.Notes).HasMaxLength(500);
        builder.HasIndex(x => new { x.ActivityId, x.EmployeeId });
        builder.HasIndex(x => new { x.ActivityId, x.ExpiryDate });
        builder.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
    }
}

internal sealed class HrSettingsConfiguration : IEntityTypeConfiguration<HrSettings>
{
    public void Configure(EntityTypeBuilder<HrSettings> builder)
    {
        builder.ToTable("HrSettings", Schemas.Hr);
        builder.Property(x => x.ShiftHours).HasPrecision(5, 2);
        builder.Property(x => x.OvertimeRate).HasPrecision(5, 2);
        builder.Property(x => x.EmployeeSocialRate).HasPrecision(5, 2);
        builder.Property(x => x.EmployerSocialRate).HasPrecision(5, 2);
        builder.HasIndex(x => x.ActivityId).IsUnique(); // one settings row per Activity
    }
}

internal sealed class LeaveTypeConfiguration : IEntityTypeConfiguration<LeaveType>
{
    public void Configure(EntityTypeBuilder<LeaveType> builder)
    {
        builder.ToTable("LeaveType", Schemas.Hr);
        builder.Property(x => x.Code).HasMaxLength(30);
        builder.Property(x => x.Name).HasMaxLength(100);
        builder.Property(x => x.NameAr).HasMaxLength(100);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(15);
        builder.Property(x => x.DaysPerYear).HasPrecision(6, 2);
        builder.Property(x => x.CarryOverMax).HasPrecision(6, 2);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
        builder.Ignore(x => x.IsActive);
        builder.Ignore(x => x.TracksBalance);
        builder.HasIndex(x => new { x.ActivityId, x.Code }).IsUnique();
    }
}

internal sealed class LeaveBalanceConfiguration : IEntityTypeConfiguration<LeaveBalance>
{
    public void Configure(EntityTypeBuilder<LeaveBalance> builder)
    {
        builder.ToTable("LeaveBalance", Schemas.Hr, t => t.HasCheckConstraint("CK_LeaveBalance_Used", "[Used] >= 0 AND [Entitled] >= 0 AND [CarriedOver] >= 0"));
        builder.Property(x => x.Entitled).HasPrecision(6, 2);
        builder.Property(x => x.CarriedOver).HasPrecision(6, 2);
        builder.Property(x => x.Used).HasPrecision(6, 2);
        builder.Ignore(x => x.Remaining);
        builder.HasIndex(x => new { x.ActivityId, x.EmployeeId, x.LeaveTypeId, x.Year }).IsUnique();
        builder.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
        builder.HasOne<LeaveType>().WithMany().HasForeignKey(x => x.LeaveTypeId);
    }
}

internal sealed class LeaveRequestConfiguration : IEntityTypeConfiguration<LeaveRequest>
{
    public void Configure(EntityTypeBuilder<LeaveRequest> builder)
    {
        builder.ToTable("LeaveRequest", Schemas.Hr, t =>
        {
            t.HasCheckConstraint("CK_LeaveRequest_Dates", "[EndDate] >= [StartDate]");
            t.HasCheckConstraint("CK_LeaveRequest_Days", "[Days] > 0");
        });
        builder.Property(x => x.Days).HasPrecision(6, 2);
        builder.Property(x => x.Reason).HasMaxLength(500);
        builder.Property(x => x.DecisionNote).HasMaxLength(500);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
        builder.HasIndex(x => new { x.ActivityId, x.EmployeeId, x.StartDate });
        builder.HasIndex(x => new { x.ActivityId, x.Status });
        builder.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
        builder.HasOne<LeaveType>().WithMany().HasForeignKey(x => x.LeaveTypeId);
    }
}

internal sealed class PublicHolidayConfiguration : IEntityTypeConfiguration<PublicHoliday>
{
    public void Configure(EntityTypeBuilder<PublicHoliday> builder)
    {
        builder.ToTable("PublicHoliday", Schemas.Hr);
        builder.Property(x => x.Name).HasMaxLength(100);
        builder.Property(x => x.NameAr).HasMaxLength(100);
        builder.HasIndex(x => new { x.ActivityId, x.Date }).IsUnique();
    }
}

internal sealed class AttendanceRecordConfiguration : IEntityTypeConfiguration<AttendanceRecord>
{
    public void Configure(EntityTypeBuilder<AttendanceRecord> builder)
    {
        builder.ToTable("AttendanceRecord", Schemas.Hr, t => t.HasCheckConstraint("CK_AttendanceRecord_Minutes", "[LateMinutes] >= 0 AND [OvertimeMinutes] >= 0"));
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
        builder.Property(x => x.Notes).HasMaxLength(250);
        builder.HasIndex(x => new { x.ActivityId, x.EmployeeId, x.Date }).IsUnique();
        builder.HasIndex(x => new { x.ActivityId, x.Date });
        builder.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
    }
}

internal sealed class EmployeeLoanConfiguration : IEntityTypeConfiguration<EmployeeLoan>
{
    public void Configure(EntityTypeBuilder<EmployeeLoan> builder)
    {
        builder.ToTable("EmployeeLoan", Schemas.Hr, t =>
        {
            t.HasCheckConstraint("CK_EmployeeLoan_Amounts", "[Principal] > 0 AND [Installment] > 0 AND [Balance] >= 0 AND [Balance] <= [Principal]");
        });
        builder.Property(x => x.Reason).HasMaxLength(250);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
        builder.HasIndex(x => new { x.ActivityId, x.EmployeeId, x.Status });
        builder.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
    }
}

internal sealed class PayrollAdjustmentConfiguration : IEntityTypeConfiguration<PayrollAdjustment>
{
    public void Configure(EntityTypeBuilder<PayrollAdjustment> builder)
    {
        builder.ToTable("PayrollAdjustment", Schemas.Hr, t => t.HasCheckConstraint("CK_PayrollAdjustment_Amount", "[Amount] > 0"));
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
        builder.Property(x => x.Description).HasMaxLength(250);
        builder.HasIndex(x => new { x.ActivityId, x.Year, x.Month });
        builder.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
    }
}

internal sealed class PayrollRunConfiguration : IEntityTypeConfiguration<PayrollRun>
{
    public void Configure(EntityTypeBuilder<PayrollRun> builder)
    {
        builder.ToTable("PayrollRun", Schemas.Hr, t => t.HasCheckConstraint("CK_PayrollRun_Period", "[Month] BETWEEN 1 AND 12 AND [Year] BETWEEN 2000 AND 2100"));
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
        builder.HasIndex(x => new { x.ActivityId, x.Year, x.Month }).IsUnique(); // one payroll per month
        builder.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Ignore(x => x.CanDelete);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
        builder.HasOne<FinancialAccount>().WithMany().HasForeignKey(x => x.FinancialAccountId);
        builder.HasOne<Expense>().WithMany().HasForeignKey(x => x.ExpenseId);
    }
}

internal sealed class PayrollLineConfiguration : IEntityTypeConfiguration<PayrollLine>
{
    public void Configure(EntityTypeBuilder<PayrollLine> builder)
    {
        builder.ToTable("PayrollLine", Schemas.Hr, t => t.HasCheckConstraint("CK_PayrollLine_Net", "[Net] >= 0"));
        builder.Property(x => x.EmployeeNumber).HasMaxLength(20);
        builder.Property(x => x.EmployeeName).HasMaxLength(150);
        builder.Property(x => x.EntitledDays).HasPrecision(6, 2);
        builder.Property(x => x.AbsentDays).HasPrecision(6, 2);
        builder.Property(x => x.UnpaidLeaveDays).HasPrecision(6, 2);
        builder.HasIndex(x => new { x.ActivityId, x.RunId, x.EmployeeId }).IsUnique();
        builder.HasIndex(x => new { x.ActivityId, x.EmployeeId });
        builder.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
    }
}
