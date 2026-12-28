using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Bmp.Ui.Tests;

/// <summary>The shell as a person sees it: the icons beside the logo, the side menu of the open group, the phone menus and the page finder.</summary>
[Collection("ui")]
public sealed class ShellTests(UiFixture ui)
{
    private static readonly string[] Pages = ["/", "/Products", "/Sales/Invoices", "/Customers", "/Inventory/OnHand", "/Hr/Employees", "/Hr/Payroll", "/Finance/Payments", "/Users"];

    [UiFact]
    public async Task The_dashboard_has_the_group_icons_and_no_side_menu()
    {
        var page = await ui.SignedInAsync("owner@alnoor.demo");

        (await page.Locator(".app-sidebar").CountAsync()).ShouldBe(0);
        (await page.Locator(".nav-groups .nav-group").CountAsync()).ShouldBeGreaterThanOrEqualTo(8); // the dashboard and seven groups
        (await page.Locator(".nav-group.active").CountAsync()).ShouldBe(1); // the dashboard is the open one
    }

    [UiFact]
    public async Task A_group_icon_opens_the_side_menu_of_that_group_only()
    {
        var page = await ui.SignedInAsync("owner@alnoor.demo");

        await page.Locator(".nav-groups a.nav-group[href='/Products']").ClickAsync();
        await page.WaitForURLAsync(u => u.EndsWith("/Products", StringComparison.Ordinal));
        (await page.Locator(".app-sidebar a[href='/Catalog/Units']").CountAsync()).ShouldBe(1);
        (await page.Locator(".app-sidebar a[href='/Inventory/OnHand']").CountAsync()).ShouldBe(0);
        (await page.Locator(".app-sidebar a[href='/Hr/Employees']").CountAsync()).ShouldBe(0);

        await page.Locator(".nav-groups a.nav-group[href='/Hr']").ClickAsync();
        await page.WaitForURLAsync(u => u.EndsWith("/Hr", StringComparison.Ordinal));
        (await page.Locator(".app-sidebar a[href='/Hr/Employees']").CountAsync()).ShouldBe(1);
        (await page.Locator(".app-sidebar a[href='/Products']").CountAsync()).ShouldBe(0);
        (await page.Locator(".nav-group.active").GetAttributeAsync("href")).ShouldBe("/Hr");
    }

    [UiFact]
    public async Task The_group_picker_beside_new_lists_every_group_and_goes_to_it()
    {
        var page = await ui.SignedInAsync("owner@alnoor.demo");

        await page.Locator("[data-group-picker]").ClickAsync();
        var items = page.Locator("[data-group-picker] ~ .dropdown-menu a.dropdown-item");
        (await items.CountAsync()).ShouldBeGreaterThanOrEqualTo(8);
        await items.Filter(new LocatorFilterOptions { Has = page.Locator("i.bi-cart-check") }).ClickAsync();
        await page.WaitForURLAsync(u => u.Contains("/Purchasing", StringComparison.Ordinal));
        (await page.Locator(".app-sidebar a[href^='/Purchasing/']").CountAsync()).ShouldBeGreaterThan(0);
    }

    [UiFact]
    public async Task The_page_finder_reaches_pages_of_every_group()
    {
        var page = await ui.SignedInAsync("owner@alnoor.demo");

        await page.Keyboard.PressAsync("Control+k");
        await page.Locator(".palette-list a").First.WaitForAsync(); // the list is drawn once the dialog has opened
        var links = await page.Locator(".palette-list a").EvaluateAllAsync<string[]>("as => as.map(a => a.getAttribute('href'))");
        links.ShouldContain("/Products");
        links.ShouldContain("/Hr/Employees");
        links.ShouldContain("/Sales/Invoices");
        links.ShouldContain("/Users");

        await page.Locator(".palette input").FillAsync("الموظفون");
        await page.Locator(".palette-list a[href='/Hr/Employees']").First.ClickAsync();
        await page.WaitForURLAsync(u => u.EndsWith("/Hr/Employees", StringComparison.Ordinal));
    }

    [UiFact]
    public async Task On_a_phone_the_bottom_bar_lists_the_groups_and_the_menu_button_opens_the_open_group()
    {
        var page = await ui.SignedInAsync("owner@alnoor.demo", phone: true);

        await page.Locator(".bottom-bar button[data-bs-target='#groupSheet']").ClickAsync();
        var sheet = page.Locator("#groupSheet");
        await sheet.Locator("a[href='/Hr']").WaitForAsync();
        (await sheet.Locator("a").CountAsync()).ShouldBeGreaterThanOrEqualTo(8);
        await sheet.Locator("a[href='/Products']").ClickAsync();
        await page.WaitForURLAsync(u => u.EndsWith("/Products", StringComparison.Ordinal));

        await page.Locator("button[aria-controls='sidebar']").ClickAsync();
        await page.Locator("#sidebar a[href='/Catalog/Units']").WaitForAsync();
        (await page.Locator("#sidebar a[href='/Hr/Employees']").CountAsync()).ShouldBe(0);
    }

    [UiFact]
    public async Task No_page_scrolls_sideways_on_a_phone_and_none_raises_a_script_error()
    {
        var page = await ui.SignedInAsync("owner@alnoor.demo", phone: true);
        var errors = new List<string>();
        page.PageError += (_, e) => errors.Add(e);
        var wide = new List<string>();
        foreach (var path in Pages)
        {
            await page.GotoAsync(ui.BaseUrl + path);
            var over = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - window.innerWidth");
            if (over > 1)
            {
                wide.Add($"{path} is {over}px wider than the screen");
            }
        }

        wide.ShouldBeEmpty();
        errors.ShouldBeEmpty();
    }

    [UiFact]
    public async Task A_cashier_gets_no_member_management_or_hr_staff_pages()
    {
        var page = await ui.SignedInAsync("cashier@alnoor.demo");

        (await page.Locator(".nav-groups a.nav-group[href='/Users']").CountAsync()).ShouldBe(0);
        (await page.Locator(".nav-groups a.nav-group").CountAsync()).ShouldBeLessThan(8);

        // the page finder lists only what the cashier may open
        await page.Keyboard.PressAsync("Control+k");
        await page.Locator(".palette-list a").First.WaitForAsync();
        var links = await page.Locator(".palette-list a").EvaluateAllAsync<string[]>("as => as.map(a => a.getAttribute('href'))");
        links.ShouldNotContain("/Users");
        links.ShouldNotContain("/Hr/Payroll");
        links.ShouldNotContain("/Hr/Employees");
        links.ShouldContain("/Hr/My");
    }
}

/// <summary>
/// Arabic pages show Arabic: a visible text, placeholder or title that equals an English entry of the resource file, and so was never put through
/// the translation, fails the test. Names the person typed (products, customers) are not entries, so they are not flagged.
/// </summary>
[Collection("ui")]
public sealed class ArabicTests(UiFixture ui)
{
    // English words that are also names in the demonstration data: shown as written on purpose.
    private static readonly HashSet<string> Names = new(StringComparer.Ordinal) { "Rent", "Owner", "Cashier", "Manager", "Accountant", "Sales", "Storekeeper", "Service", "Services", "Piece", "Box", "Carton", "Hour", "Gram", "Kilogram", "Litre", "Metre", "Computers", "Accessories", "Electricity and water", "Service fees", "Main Branch", "Main Warehouse" };

    private static HashSet<string> EnglishEntries()
    {
        var xml = System.Xml.Linq.XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Resources", "SharedResource.ar.resx"));
        var entries = new HashSet<string>(StringComparer.Ordinal);
        foreach (var data in xml.Root!.Elements("data"))
        {
            var key = data.Attribute("name")!.Value;
            var value = data.Element("value")!.Value;
            if (key.Length >= 3 && key != value && Regex.IsMatch(key, "[A-Za-z]{3}") && !key.StartsWith("Errors.", StringComparison.Ordinal) && !key.StartsWith("Enum.", StringComparison.Ordinal)
                && !key.Contains('{', StringComparison.Ordinal) && !Names.Contains(key))
            {
                entries.Add(key);
            }
        }

        return entries;
    }

    [UiFact]
    public async Task No_page_of_the_menu_shows_an_untranslated_label_in_Arabic()
    {
        var entries = EnglishEntries();
        entries.Count.ShouldBeGreaterThan(300);
        var page = await ui.SignedInAsync("owner@alnoor.demo");
        var hrefs = await page.Locator(".page-index-list a.side-link").EvaluateAllAsync<string[]>("as => [...new Set(as.map(a => a.getAttribute('href')))]");
        hrefs.Length.ShouldBeGreaterThan(30);

        var found = new List<string>();
        foreach (var href in hrefs)
        {
            await page.GotoAsync(ui.BaseUrl + href);
            var texts = await page.EvaluateAsync<string[]>("""
                () => {
                  const out = [];
                  const walker = document.createTreeWalker(document.querySelector('#content') || document.body, NodeFilter.SHOW_TEXT);
                  for (let n; (n = walker.nextNode());) {
                    const tag = n.parentElement?.tagName;
                    if (tag === 'SCRIPT' || tag === 'STYLE') continue;
                    const t = n.textContent.trim(); if (t) out.push(t);
                  }
                  document.querySelectorAll('[placeholder],[title],[aria-label]').forEach(e => ['placeholder', 'title', 'aria-label'].forEach(a => { const v = e.getAttribute(a); if (v) out.push(v); }));
                  return out;
                }
                """);
            found.AddRange(texts.Where(entries.Contains).Distinct().Select(t => $"{href}: \"{t}\""));
        }

        found.ShouldBeEmpty();
    }
}
