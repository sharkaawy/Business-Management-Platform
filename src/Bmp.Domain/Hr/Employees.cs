using Bmp.Domain.Common;
using Bmp.Domain.Core;

namespace Bmp.Domain.Hr;

public enum EmployeeGender
{
    Male,
    Female,
}

public enum EmploymentType
{
    FullTime,
    PartTime,
    Contract,
    Temporary,
}

public enum EmployeeStatus
{
    Active,
    Terminated,
}

public enum HrDocumentType
{
    Passport,
    CivilId,
    Residency,
    LabourCard,
    DrivingLicence,
    Contract,
    Certificate,
    Medical,
    Other,
}

/// <summary>Plain text clean-up the HR entities share.</summary>
internal static class HrText
{
    public static string? Trim(string? value, int max, Dictionary<string, string[]> errors, string field)
    {
        var text = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (text is not null && text.Length > max)
        {
            errors[field] = ["Errors.Hr.TextTooLong"];
        }

        return text;
    }

    public static string Required(string? value, int max, Dictionary<string, string[]> errors, string field)
    {
        var text = value?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            errors[field] = ["Errors.Required"];
        }
        else if (text.Length > max)
        {
            errors[field] = ["Errors.Hr.TextTooLong"];
        }

        return text;
    }

    public static Error? Fail(Dictionary<string, string[]> errors) =>
        errors.Count == 0 ? null : Error.Validation("HR-1", "Errors.Validation", errors);
}

/// <summary>An organisational unit (HR-2). Used departments are switched off, never deleted.</summary>
public sealed class Department : TenantEntity, IHasRowVersion, IAudited
{
    private Department()
    {
        Code = Name = string.Empty;
    }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public string? NameAr { get; private set; }

    public RecordStatus Status { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public bool IsActive => Status == RecordStatus.Active;

    public static Result<Department> Create(string code, string name, string? nameAr)
    {
        var errors = new Dictionary<string, string[]>();
        var department = new Department
        {
            Code = HrText.Required(code, 30, errors, nameof(Code)).ToUpperInvariant(),
            Name = HrText.Required(name, 100, errors, nameof(Name)),
            NameAr = HrText.Trim(nameAr, 100, errors, nameof(NameAr)),
            Status = RecordStatus.Active,
        };
        return HrText.Fail(errors) is { } error ? error : department;
    }

    public Result Update(string name, string? nameAr)
    {
        var errors = new Dictionary<string, string[]>();
        var newName = HrText.Required(name, 100, errors, nameof(Name));
        var newNameAr = HrText.Trim(nameAr, 100, errors, nameof(NameAr));
        if (HrText.Fail(errors) is { } error)
        {
            return error;
        }

        Name = newName;
        NameAr = newNameAr;
        return Result.Success();
    }

    public void SetActive(bool active) => Status = active ? RecordStatus.Active : RecordStatus.Inactive;
}

/// <summary>A job title (HR-2).</summary>
public sealed class JobPosition : TenantEntity, IHasRowVersion, IAudited
{
    private JobPosition()
    {
        Code = Name = string.Empty;
    }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public string? NameAr { get; private set; }

    public RecordStatus Status { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public bool IsActive => Status == RecordStatus.Active;

    public static Result<JobPosition> Create(string code, string name, string? nameAr)
    {
        var errors = new Dictionary<string, string[]>();
        var position = new JobPosition
        {
            Code = HrText.Required(code, 30, errors, nameof(Code)).ToUpperInvariant(),
            Name = HrText.Required(name, 100, errors, nameof(Name)),
            NameAr = HrText.Trim(nameAr, 100, errors, nameof(NameAr)),
            Status = RecordStatus.Active,
        };
        return HrText.Fail(errors) is { } error ? error : position;
    }

    public Result Update(string name, string? nameAr)
    {
        var errors = new Dictionary<string, string[]>();
        var newName = HrText.Required(name, 100, errors, nameof(Name));
        var newNameAr = HrText.Trim(nameAr, 100, errors, nameof(NameAr));
        if (HrText.Fail(errors) is { } error)
        {
            return error;
        }

        Name = newName;
        NameAr = newNameAr;
        return Result.Success();
    }

    public void SetActive(bool active) => Status = active ? RecordStatus.Active : RecordStatus.Inactive;
}

/// <summary>The personal and job data of an employee. Pay lives apart (<see cref="Employee.SetSalary"/>) because it needs its own permission.</summary>
public sealed record EmployeeDetails(
    string FullName, string? FullNameAr, EmployeeGender Gender, DateOnly? DateOfBirth, string? Nationality, string? CivilId, string? PassportNumber,
    string? Email, string? Phone, string? Address, string? EmergencyContactName, string? EmergencyContactPhone,
    Guid? DepartmentId, Guid? PositionId, Guid? ManagerId, Guid? BranchId, DateOnly HireDate, DateOnly? ProbationEndDate, EmploymentType EmploymentType,
    string? BankName, string? BankAccountNumber, string? Iban, string? SocialInsuranceNumber, bool SocialInsuranceApplies, string? Notes);

/// <summary>HR-3: the employee file. Terminated employees stay on file for the history (payslips, leave).</summary>
public sealed class Employee : TenantEntity, IHasRowVersion, IAudited
{
    private Employee()
    {
        EmployeeNumber = FullName = string.Empty;
    }

    public string EmployeeNumber { get; private set; }

    public string FullName { get; private set; }

    public string? FullNameAr { get; private set; }

    public EmployeeGender Gender { get; private set; }

    public DateOnly? DateOfBirth { get; private set; }

    /// <summary>ISO country code (OM, EG, IN...). OM decides the social insurance default.</summary>
    public string? Nationality { get; private set; }

    public string? CivilId { get; private set; }

    public string? PassportNumber { get; private set; }

    public string? Email { get; private set; }

    public string? Phone { get; private set; }

    public string? Address { get; private set; }

    public string? EmergencyContactName { get; private set; }

    public string? EmergencyContactPhone { get; private set; }

    public Guid? DepartmentId { get; private set; }

    public Guid? PositionId { get; private set; }

    public Guid? ManagerId { get; private set; }

    public Guid? BranchId { get; private set; }

    public DateOnly HireDate { get; private set; }

    public DateOnly? ProbationEndDate { get; private set; }

    public EmploymentType EmploymentType { get; private set; }

    public EmployeeStatus Status { get; private set; }

    public DateOnly? TerminationDate { get; private set; }

    public string? TerminationReason { get; private set; }

    /// <summary>The end-of-service amount worked out when the employee left; a snapshot, not a payment.</summary>
    public Money? EndOfServiceAmount { get; private set; }

    public string? BankName { get; private set; }

    public string? BankAccountNumber { get; private set; }

    public string? Iban { get; private set; }

    public string? SocialInsuranceNumber { get; private set; }

    /// <summary>HR-9: social insurance is deducted for this employee (Omanis by default).</summary>
    public bool SocialInsuranceApplies { get; private set; }

    public string? Notes { get; private set; }

    /// <summary>The user who signs in as this employee (self service). Null when the employee has no account.</summary>
    public Guid? UserId { get; private set; }

    [Sensitive]
    public Money BasicSalary { get; private set; }

    [Sensitive]
    public Money HousingAllowance { get; private set; }

    [Sensitive]
    public Money TransportAllowance { get; private set; }

    [Sensitive]
    public Money OtherAllowance { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public bool IsActive => Status == EmployeeStatus.Active;

    /// <summary>Basic pay plus the fixed allowances: the monthly wage before deductions.</summary>
    public Money FixedPay => BasicSalary + HousingAllowance + TransportAllowance + OtherAllowance;

    public static Result<Employee> Create(string employeeNumber, EmployeeDetails details)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(employeeNumber);
        var employee = new Employee { EmployeeNumber = employeeNumber.Trim().ToUpperInvariant(), Status = EmployeeStatus.Active };
        var applied = employee.Apply(details);
        return applied.IsFailure ? applied.Error : employee;
    }

    public Result Update(EmployeeDetails details) => Apply(details);

    /// <summary>HR-4: basic pay is above zero; allowances are not negative.</summary>
    public Result SetSalary(Money basic, Money housing, Money transport, Money other)
    {
        var errors = new Dictionary<string, string[]>();
        if (basic.Amount <= 0m)
        {
            errors[nameof(BasicSalary)] = ["Errors.Hr.SalaryInvalid"];
        }

        if (housing.IsNegative || transport.IsNegative || other.IsNegative)
        {
            errors[nameof(HousingAllowance)] = ["Errors.Hr.SalaryInvalid"];
        }

        if (HrText.Fail(errors) is { } error)
        {
            return error;
        }

        BasicSalary = basic;
        HousingAllowance = housing;
        TransportAllowance = transport;
        OtherAllowance = other;
        return Result.Success();
    }

    public Result Terminate(DateOnly date, string? reason, Money endOfService)
    {
        if (Status == EmployeeStatus.Terminated)
        {
            return Error.BusinessRule("HR-5", "Errors.Hr.AlreadyTerminated");
        }

        if (date < HireDate)
        {
            return Error.Validation("HR-5", "Errors.Hr.TerminationBeforeHire");
        }

        Status = EmployeeStatus.Terminated;
        TerminationDate = date;
        TerminationReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        EndOfServiceAmount = endOfService;
        return Result.Success();
    }

    public Result Reinstate()
    {
        if (Status == EmployeeStatus.Active)
        {
            return Error.BusinessRule("HR-5", "Errors.Hr.NotTerminated");
        }

        Status = EmployeeStatus.Active;
        TerminationDate = null;
        TerminationReason = null;
        EndOfServiceAmount = null;
        return Result.Success();
    }

    /// <summary>Links or unlinks the sign-in account (HR-10). Whether the user is a member is checked by the handler.</summary>
    public void LinkUser(Guid? userId) => UserId = userId;

    private Result Apply(EmployeeDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        var errors = new Dictionary<string, string[]>();
        var fullName = HrText.Required(details.FullName, 150, errors, nameof(FullName));
        var fullNameAr = HrText.Trim(details.FullNameAr, 150, errors, nameof(FullNameAr));
        var nationality = HrText.Trim(details.Nationality, 2, errors, nameof(Nationality))?.ToUpperInvariant();
        var civilId = HrText.Trim(details.CivilId, 30, errors, nameof(CivilId));
        var passport = HrText.Trim(details.PassportNumber, 30, errors, nameof(PassportNumber));
        var email = HrText.Trim(details.Email, 150, errors, nameof(Email));
        var phone = HrText.Trim(details.Phone, 30, errors, nameof(Phone));
        var address = HrText.Trim(details.Address, 250, errors, nameof(Address));
        var emergencyName = HrText.Trim(details.EmergencyContactName, 100, errors, nameof(EmergencyContactName));
        var emergencyPhone = HrText.Trim(details.EmergencyContactPhone, 30, errors, nameof(EmergencyContactPhone));
        var bankName = HrText.Trim(details.BankName, 100, errors, nameof(BankName));
        var account = HrText.Trim(details.BankAccountNumber, 50, errors, nameof(BankAccountNumber));
        var iban = HrText.Trim(details.Iban, 34, errors, nameof(Iban));
        var insurance = HrText.Trim(details.SocialInsuranceNumber, 30, errors, nameof(SocialInsuranceNumber));
        var notes = HrText.Trim(details.Notes, 1000, errors, nameof(Notes));

        if (email is not null && (!email.Contains('@', StringComparison.Ordinal) || email.Contains(' ', StringComparison.Ordinal)))
        {
            errors[nameof(Email)] = ["Errors.Hr.EmailInvalid"];
        }

        if (details.DateOfBirth is { } birth && birth >= details.HireDate)
        {
            errors[nameof(DateOfBirth)] = ["Errors.Hr.BirthAfterHire"];
        }

        if (details.ProbationEndDate is { } probation && probation < details.HireDate)
        {
            errors[nameof(ProbationEndDate)] = ["Errors.Hr.ProbationBeforeHire"];
        }

        if (details.ManagerId == Id && Id != Guid.Empty)
        {
            errors[nameof(ManagerId)] = ["Errors.Hr.OwnManager"];
        }

        if (HrText.Fail(errors) is { } error)
        {
            return error;
        }

        FullName = fullName;
        FullNameAr = fullNameAr;
        Gender = details.Gender;
        DateOfBirth = details.DateOfBirth;
        Nationality = nationality;
        CivilId = civilId;
        PassportNumber = passport;
        Email = email;
        Phone = phone;
        Address = address;
        EmergencyContactName = emergencyName;
        EmergencyContactPhone = emergencyPhone;
        DepartmentId = details.DepartmentId;
        PositionId = details.PositionId;
        ManagerId = details.ManagerId;
        BranchId = details.BranchId;
        HireDate = details.HireDate;
        ProbationEndDate = details.ProbationEndDate;
        EmploymentType = details.EmploymentType;
        BankName = bankName;
        BankAccountNumber = account;
        Iban = iban;
        SocialInsuranceNumber = insurance;
        SocialInsuranceApplies = details.SocialInsuranceApplies;
        Notes = notes;
        return Result.Success();
    }
}

/// <summary>HR-6: a paper that expires (passport, residency, labour card...). The dashboard warns before the date.</summary>
public sealed class EmployeeDocument : TenantEntity, IHasRowVersion, IAudited
{
    private EmployeeDocument()
    {
    }

    public Guid EmployeeId { get; private set; }

    public HrDocumentType DocumentType { get; private set; }

    public string? Number { get; private set; }

    public DateOnly? IssueDate { get; private set; }

    public DateOnly? ExpiryDate { get; private set; }

    public string? Notes { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public static Result<EmployeeDocument> Create(Guid employeeId, HrDocumentType type, string? number, DateOnly? issued, DateOnly? expires, string? notes)
    {
        var errors = new Dictionary<string, string[]>();
        var document = new EmployeeDocument
        {
            EmployeeId = employeeId,
            DocumentType = type,
            Number = HrText.Trim(number, 50, errors, nameof(Number)),
            IssueDate = issued,
            ExpiryDate = expires,
            Notes = HrText.Trim(notes, 500, errors, nameof(Notes)),
        };
        if (issued is { } from && expires is { } to && to < from)
        {
            errors[nameof(ExpiryDate)] = ["Errors.Hr.ExpiryBeforeIssue"];
        }

        return HrText.Fail(errors) is { } error ? error : document;
    }
}

/// <summary>
/// HR-7, HR-8, HR-9: the Activity's HR rules in one row, created with the defaults of the Sultanate of Oman and edited by the
/// owner. Percentages are whole numbers (7 means 7%).
/// </summary>
public sealed class HrSettings : TenantEntity, IHasRowVersion, IAudited
{
    private HrSettings()
    {
    }

    /// <summary>Bit per <see cref="DayOfWeek"/> (bit 5 is Friday). Default: Friday and Saturday.</summary>
    public int WeekendMask { get; private set; }

    public TimeOnly ShiftStart { get; private set; }

    public decimal ShiftHours { get; private set; }

    public int LateGraceMinutes { get; private set; }

    /// <summary>Pay per overtime hour as a multiple of the normal hour (1.25 = 125%).</summary>
    public decimal OvertimeRate { get; private set; }

    /// <summary>The divisor for a day's pay. The Omani convention is a 30-day month.</summary>
    public int DaysPerMonth { get; private set; }

    public decimal EmployeeSocialRate { get; private set; }

    public decimal EmployerSocialRate { get; private set; }

    /// <summary>The highest monthly wage the social insurance is worked out on.</summary>
    public Money SocialInsuranceCap { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public static HrSettings Oman() => new()
    {
        WeekendMask = (1 << (int)DayOfWeek.Friday) | (1 << (int)DayOfWeek.Saturday),
        ShiftStart = new TimeOnly(8, 0),
        ShiftHours = 8m,
        LateGraceMinutes = 10,
        OvertimeRate = 1.25m,
        DaysPerMonth = 30,
        EmployeeSocialRate = 7m,
        EmployerSocialRate = 11.5m,
        SocialInsuranceCap = Money.Of(3000m),
    };

    public bool IsWeekend(DateOnly date) => (WeekendMask & (1 << (int)date.DayOfWeek)) != 0;

    public Result Update(
        int weekendMask, TimeOnly shiftStart, decimal shiftHours, int lateGraceMinutes, decimal overtimeRate, int daysPerMonth,
        decimal employeeSocialRate, decimal employerSocialRate, Money socialInsuranceCap)
    {
        var errors = new Dictionary<string, string[]>();
        if (weekendMask is < 0 or > 127)
        {
            errors[nameof(WeekendMask)] = ["Errors.Hr.SettingsInvalid"];
        }

        if (shiftHours is <= 0m or > 24m)
        {
            errors[nameof(ShiftHours)] = ["Errors.Hr.SettingsInvalid"];
        }

        if (lateGraceMinutes is < 0 or > 240)
        {
            errors[nameof(LateGraceMinutes)] = ["Errors.Hr.SettingsInvalid"];
        }

        if (overtimeRate is < 1m or > 5m)
        {
            errors[nameof(OvertimeRate)] = ["Errors.Hr.SettingsInvalid"];
        }

        if (daysPerMonth is < 26 or > 31)
        {
            errors[nameof(DaysPerMonth)] = ["Errors.Hr.SettingsInvalid"];
        }

        if (employeeSocialRate is < 0m or > 50m || employerSocialRate is < 0m or > 50m)
        {
            errors[nameof(EmployeeSocialRate)] = ["Errors.Hr.SettingsInvalid"];
        }

        if (socialInsuranceCap.IsNegative)
        {
            errors[nameof(SocialInsuranceCap)] = ["Errors.Hr.SettingsInvalid"];
        }

        if (HrText.Fail(errors) is { } error)
        {
            return error;
        }

        WeekendMask = weekendMask;
        ShiftStart = shiftStart;
        ShiftHours = shiftHours;
        LateGraceMinutes = lateGraceMinutes;
        OvertimeRate = overtimeRate;
        DaysPerMonth = daysPerMonth;
        EmployeeSocialRate = employeeSocialRate;
        EmployerSocialRate = employerSocialRate;
        SocialInsuranceCap = socialInsuranceCap;
        return Result.Success();
    }
}
