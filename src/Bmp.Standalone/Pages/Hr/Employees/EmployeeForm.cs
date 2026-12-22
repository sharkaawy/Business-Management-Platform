using Bmp.Application.Branches;
using Bmp.Application.Hr;
using Bmp.Domain.Hr;

namespace Bmp.Web.Pages.Hr.Employees;

/// <summary>What the employee form posts. Turns into the <see cref="EmployeeDetails"/> the handlers take.</summary>
public sealed class EmployeeForm
{
    public string FullName { get; set; } = string.Empty;

    public string? FullNameAr { get; set; }

    public EmployeeGender Gender { get; set; }

    public DateOnly? DateOfBirth { get; set; }

    public string? Nationality { get; set; } = "OM";

    public string? CivilId { get; set; }

    public string? PassportNumber { get; set; }

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public string? Address { get; set; }

    public string? EmergencyContactName { get; set; }

    public string? EmergencyContactPhone { get; set; }

    public Guid? DepartmentId { get; set; }

    public Guid? PositionId { get; set; }

    public Guid? ManagerId { get; set; }

    public Guid? BranchId { get; set; }

    public DateOnly HireDate { get; set; }

    public DateOnly? ProbationEndDate { get; set; }

    public EmploymentType EmploymentType { get; set; }

    public string? BankName { get; set; }

    public string? BankAccountNumber { get; set; }

    public string? Iban { get; set; }

    public string? SocialInsuranceNumber { get; set; }

    public bool SocialInsuranceApplies { get; set; } = true;

    public string? Notes { get; set; }

    public EmployeeDetails ToDetails() => new(
        FullName, FullNameAr, Gender, DateOfBirth, Nationality, CivilId, PassportNumber, Email, Phone, Address, EmergencyContactName, EmergencyContactPhone,
        DepartmentId, PositionId, ManagerId, BranchId, HireDate, ProbationEndDate, EmploymentType, BankName, BankAccountNumber, Iban, SocialInsuranceNumber,
        SocialInsuranceApplies, Notes);

    public static EmployeeForm From(EmployeeDetails d) => new()
    {
        FullName = d.FullName, FullNameAr = d.FullNameAr, Gender = d.Gender, DateOfBirth = d.DateOfBirth, Nationality = d.Nationality, CivilId = d.CivilId,
        PassportNumber = d.PassportNumber, Email = d.Email, Phone = d.Phone, Address = d.Address, EmergencyContactName = d.EmergencyContactName,
        EmergencyContactPhone = d.EmergencyContactPhone, DepartmentId = d.DepartmentId, PositionId = d.PositionId, ManagerId = d.ManagerId, BranchId = d.BranchId,
        HireDate = d.HireDate, ProbationEndDate = d.ProbationEndDate, EmploymentType = d.EmploymentType, BankName = d.BankName, BankAccountNumber = d.BankAccountNumber,
        Iban = d.Iban, SocialInsuranceNumber = d.SocialInsuranceNumber, SocialInsuranceApplies = d.SocialInsuranceApplies, Notes = d.Notes,
    };
}

/// <summary>The form with the lists its drop-downs need.</summary>
public sealed record EmployeeFields(
    EmployeeForm Form, IReadOnlyList<HrLookupView> Departments, IReadOnlyList<HrLookupView> Positions, IReadOnlyList<EmployeeListItem> Employees,
    IReadOnlyList<BranchView> Branches, Guid? SelfId);
