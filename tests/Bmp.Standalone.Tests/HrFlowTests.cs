using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Bmp.Standalone.Tests;

/// <summary>The HR section through the screens: the employee file, leave, attendance and a payroll that is paid into an expense.</summary>
public sealed partial class StandaloneHostTests
{
    private async Task<HttpClient> SignInAsync(string email)
    {
        var client = Client();
        var token = RequestVerificationToken().Match(await client.GetStringAsync("/Account/Login")).Groups[1].Value;
        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Input.Email"] = email,
            ["Input.Password"] = fixture.Secret("Demo:Password"),
            ["__RequestVerificationToken"] = token,
        }));
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync());
        return client;
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string getPath, string postPath, Dictionary<string, string> fields)
    {
        var token = RequestVerificationToken().Match(await client.GetStringAsync(getPath)).Groups[1].Value;
        fields["__RequestVerificationToken"] = token;
        return await client.PostAsync(postPath, new FormUrlEncodedContent(fields));
    }

    private static string FirstOption(string html, string selectName)
    {
        var select = Regex.Match(html, $"<select[^>]*name=\"{selectName}\"[^>]*>(.*?)</select>", RegexOptions.Singleline);
        select.Success.ShouldBeTrue($"no select named {selectName}");
        return Regex.Match(select.Groups[1].Value, "<option[^>]*value=\"([0-9a-f-]{36})\"").Groups[1].Value;
    }

    [Fact]
    public async Task The_owner_hires_an_employee_approves_leave_marks_attendance_and_pays_the_month_into_an_expense()
    {
        var client = await SignInAsync("owner@alnoor.demo");
        var name = "Hr Flow " + Guid.NewGuid().ToString("N")[..6];

        // the pages open
        foreach (var path in new[] { "/Hr", "/Hr/Employees", "/Hr/Structure", "/Hr/Leave", "/Hr/Leave/Setup", "/Hr/Attendance", "/Hr/Attendance/Month", "/Hr/Payroll", "/Hr/Payroll/Extras", "/Hr/Settings", "/Hr/My" })
        {
            var open = await client.GetAsync(path);
            open.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        }

        // hire: the form posts as Form.* and lands on the new employee's page
        var hired = await PostAsync(client, "/Hr/Employees", "/Hr/Employees?handler=Create", new()
        {
            ["Form.FullName"] = name,
            ["Form.Gender"] = "Male",
            ["Form.Nationality"] = "OM",
            ["Form.HireDate"] = "2025-01-01",
            ["Form.EmploymentType"] = "FullTime",
            ["Form.SocialInsuranceApplies"] = "true",
        });
        hired.StatusCode.ShouldBe(HttpStatusCode.Redirect, await hired.Content.ReadAsStringAsync());
        var details = hired.Headers.Location!.OriginalString;
        details.ShouldStartWith("/Hr/Employees/Details/");
        var employeeId = details.Split('/').Last().Split('?')[0];

        var page = await client.GetStringAsync(details);
        page.ShouldContain(name);
        page.ShouldContain("EMP-");

        // salary
        var salary = await PostAsync(client, details, details + "?handler=Salary", new() { ["Basic"] = "500", ["Housing"] = "100", ["Transport"] = "50", ["OtherAllowance"] = "0" });
        salary.StatusCode.ShouldBe(HttpStatusCode.OK, await salary.Content.ReadAsStringAsync());
        (await client.GetStringAsync(details + "?tab=salary")).ShouldContain("650.000");

        // leave: asked for by HR, then approved
        var leave = await client.GetStringAsync("/Hr/Leave");
        var leaveTypeId = FirstOption(leave, "LeaveTypeId");
        var asked = await PostAsync(client, "/Hr/Leave", "/Hr/Leave?handler=Create", new()
        {
            ["EmployeeId"] = employeeId,
            ["LeaveTypeId"] = leaveTypeId,
            ["StartDate"] = "2025-02-02",
            ["EndDate"] = "2025-02-03",
        });
        asked.StatusCode.ShouldBe(HttpStatusCode.OK, await asked.Content.ReadAsStringAsync());
        var pending = await client.GetStringAsync("/Hr/Leave");
        pending.ShouldContain(name);
        var requestId = Regex.Match(pending, "name=\"TargetId\" value=\"([0-9a-f-]{36})\"").Groups[1].Value;
        requestId.ShouldNotBeEmpty();
        var approved = await PostAsync(client, "/Hr/Leave", "/Hr/Leave?handler=Approve", new() { ["TargetId"] = requestId });
        approved.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetStringAsync("/Hr/Leave?status=Approved")).ShouldContain(name);

        // attendance for a day
        var sheet = await PostAsync(client, "/Hr/Attendance?date=2025-02-09", "/Hr/Attendance?date=2025-02-09", new()
        {
            ["Ids"] = employeeId,
            ["Statuses"] = "Present",
            ["CheckIns"] = "08:30",
            ["CheckOuts"] = "17:00",
            ["Notes"] = string.Empty,
        });
        sheet.StatusCode.ShouldBe(HttpStatusCode.OK, await sheet.Content.ReadAsStringAsync());
        (await client.GetStringAsync("/Hr/Attendance/Month?year=2025&month=2")).ShouldContain(name);

        // payroll for a month: build, approve, pay
        var runs = await client.GetStringAsync("/Hr/Payroll");
        var created = await PostAsync(client, "/Hr/Payroll", "/Hr/Payroll?handler=Create", new()
        {
            ["Year"] = "2025",
            ["Month"] = "2",
            ["BranchId"] = FirstOption(runs, "BranchId"),
        });
        created.StatusCode.ShouldBe(HttpStatusCode.Redirect, await created.Content.ReadAsStringAsync());
        var run = created.Headers.Location!.OriginalString;
        var runPage = await client.GetStringAsync(run);
        runPage.ShouldContain(name);

        // a draft has no bank file: the page comes back with a message, not a file
        var draftFile = await client.GetAsync(run + "?handler=Export&kind=BankTransfer");
        draftFile.Content.Headers.ContentType!.MediaType.ShouldBe("text/html");

        var approve = await PostAsync(client, run, run + "?handler=Approve", []);
        approve.StatusCode.ShouldBe(HttpStatusCode.OK, await approve.Content.ReadAsStringAsync());
        var approvedPage = await client.GetStringAsync(run);
        var accountId = FirstOption(approvedPage, "FinancialAccountId");
        var paid = await PostAsync(client, run, run + "?handler=Pay", new() { ["FinancialAccountId"] = accountId });
        paid.StatusCode.ShouldBe(HttpStatusCode.OK, await paid.Content.ReadAsStringAsync());
        var paidPage = await client.GetStringAsync(run);
        paidPage.ShouldContain("/Finance/Expenses/Details/"); // the expense it recorded

        // the employee's own page: link the owner's account, then the month's payslip and a leave request are theirs to see
        var detailsPage = await client.GetStringAsync(details);
        var owner = Regex.Match(detailsPage, "<option value=\"([0-9a-f-]{36})\"[^>]*>[^<]*owner@alnoor.demo");
        owner.Success.ShouldBeTrue();
        var linked = await PostAsync(client, details, details + "?handler=Link", new() { ["UserId"] = owner.Groups[1].Value });
        linked.StatusCode.ShouldBe(HttpStatusCode.OK, await linked.Content.ReadAsStringAsync());
        var mine = await client.GetStringAsync("/Hr/My");
        mine.ShouldContain("2025-02");
        var mySlip = Regex.Match(mine, "href=\"(/Hr/My/Payslip/[0-9a-f-]{36})\"");
        mySlip.Success.ShouldBeTrue();
        (await client.GetAsync(mySlip.Groups[1].Value)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var myLeave = await PostAsync(client, "/Hr/My", "/Hr/My?handler=Request", new()
        {
            ["LeaveTypeId"] = FirstOption(mine, "LeaveTypeId"),
            ["StartDate"] = "2027-03-07",
            ["EndDate"] = "2027-03-08",
            ["Reason"] = "Family",
        });
        myLeave.StatusCode.ShouldBe(HttpStatusCode.OK, await myLeave.Content.ReadAsStringAsync());
        (await client.GetStringAsync("/Hr/My")).ShouldContain("2027-03-07");

        // the files for the bank and the insurance fund come from the approved run
        var bank = await client.GetAsync(run + "?handler=Export&kind=BankTransfer");
        bank.StatusCode.ShouldBe(HttpStatusCode.OK);
        bank.Content.Headers.ContentType!.MediaType.ShouldBe("text/csv");
        var csv = await bank.Content.ReadAsStringAsync();
        csv.ShouldContain(name);
        csv.ShouldContain("OMR");
        csv.ShouldContain("2025-02");
        foreach (var kind in new[] { "Pasi", "Register" })
        {
            var sheetFile = await client.GetAsync(run + "?handler=Export&kind=" + kind);
            sheetFile.Content.Headers.ContentType!.MediaType.ShouldBe("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
            (await sheetFile.Content.ReadAsByteArrayAsync()).Take(2).ShouldBe("PK"u8.ToArray());
        }

        // attendance from a file: a wrong line saves nothing, a good file is written
        var number = Regex.Match(page, "EMP-[0-9]+").Value;
        var wrong = await PostAsync(client, "/Hr/Attendance/Import", "/Hr/Attendance/Import", new() { ["Csv"] = "NOPE-1,2025-02-10,08:00,16:00" });
        wrong.StatusCode.ShouldBe(HttpStatusCode.OK);
        var wrongHtml = await wrong.Content.ReadAsStringAsync();
        wrongHtml.ShouldContain("NOPE-1");
        wrongHtml.ShouldContain("alert-danger");
        var imported = await PostAsync(client, "/Hr/Attendance/Import", "/Hr/Attendance/Import", new() { ["Csv"] = $"employee,date,in,out\r\n{number},2025-02-10,08:00,16:30\r\n{number},2025-02-11,,,Absent" });
        imported.StatusCode.ShouldBe(HttpStatusCode.OK);
        var importedHtml = await imported.Content.ReadAsStringAsync();
        importedHtml.ShouldContain("alert-success");
        (await client.GetStringAsync("/Hr/Attendance?date=2025-02-11")).ShouldContain(name);

        // the documents that expire soon have a page
        (await client.GetAsync("/Hr/Employees/Expiring")).StatusCode.ShouldBe(HttpStatusCode.OK);

        // the payslip prints
        var slip = await client.GetAsync($"/Hr/Payroll/Payslip/{run.Split('/').Last()}/{employeeId}");
        slip.StatusCode.ShouldBe(HttpStatusCode.OK, await slip.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_cashier_sees_only_the_own_hr_page_in_the_menu_and_gets_no_payroll_data()
    {
        var client = await SignInAsync("cashier@alnoor.demo");

        var home = await client.GetStringAsync("/");
        home.ShouldContain("/Hr/My");
        home.ShouldNotContain("/Hr/Payroll");
        home.ShouldNotContain("/Hr/Employees");

        (await client.GetAsync("/Hr/My")).StatusCode.ShouldBe(HttpStatusCode.OK);
        var payroll = await client.GetStringAsync("/Hr/Payroll");
        payroll.ShouldNotContain("EMP-");
        payroll.ShouldNotContain("New payroll");
    }
}
