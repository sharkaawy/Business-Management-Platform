using Microsoft.Playwright;

namespace Bmp.Ui.Tests;

/// <summary>The platform admin's backup page, as a person uses it.</summary>
[Collection("ui")]
public sealed class BackupTests(UiFixture ui)
{
    [UiFact]
    public async Task The_platform_admin_makes_a_backup_and_sees_it_listed_on_desktop_and_phone()
    {
        foreach (var phone in new[] { false, true })
        {
            var page = await ui.SignedInAsync("admin@bmp.local", phone, ui.Secret("PlatformAdmin:Password"));
            await page.GotoAsync(ui.BaseUrl + "/Admin/Backups");
            var before = await page.Locator("tbody tr").CountAsync();

            await page.Locator("form[action*='handler=Create'] button[type=submit]").ClickAsync();
            await page.Locator(".alert-success").WaitForAsync();
            (await page.Locator("tbody tr").CountAsync()).ShouldBe(before + 1);
            (await page.Locator("tbody tr a[href*='handler=Download']").First.IsVisibleAsync()).ShouldBeTrue();

            var over = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - window.innerWidth");
            over.ShouldBeLessThanOrEqualTo(1, phone ? "the page scrolls sideways on a phone" : "the page scrolls sideways");

            if (Environment.GetEnvironmentVariable("BMP_UI_SHOTS") is { Length: > 0 } folder)
            {
                await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(folder, phone ? "backups-phone.png" : "backups.png"), FullPage = true });
            }
        }
    }

    [UiFact]
    public async Task A_company_owner_does_not_get_the_backup_page()
    {
        var page = await ui.SignedInAsync("owner@alnoor.demo");
        var response = await page.GotoAsync(ui.BaseUrl + "/Admin/Backups");
        page.Url.ShouldNotContain("/Admin/Backups");
        (await page.Locator("form[action*='handler=Create']").CountAsync()).ShouldBe(0);
        response!.Ok.ShouldBeTrue(); // sent to the access-denied page, not an error
    }
}
