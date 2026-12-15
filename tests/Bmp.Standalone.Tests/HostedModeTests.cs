using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Bmp.Standalone.Tests;

/// <summary>The same host started as a web host would start it: the mode only moves defaults, so these are the ones that matter.</summary>
public sealed class HostedHostFixture : StandaloneHostFixture
{
    protected override string Mode => "Hosted";
}

[Collection("Standalone host")] // process-wide variables: one class at a time
public sealed partial class HostedModeTests(HostedHostFixture fixture) : IClassFixture<HostedHostFixture>
{
    private HttpClient Client() => fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task The_sign_in_cookie_is_marked_secure_because_a_web_host_serves_https()
    {
        var client = Client();
        var page = await client.GetStringAsync("/Account/Login");
        var token = RequestVerificationToken().Match(page).Groups[1].Value;

        var signIn = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Input.Email"] = "owner@alnoor.demo",
            ["Input.Password"] = fixture.Secret("Demo:Password"),
            ["__RequestVerificationToken"] = token,
        }));

        signIn.StatusCode.ShouldBe(HttpStatusCode.Redirect, await signIn.Content.ReadAsStringAsync());
        StandaloneHostTests.AuthCookie(signIn).ShouldContain("secure", Case.Insensitive);
    }

    [Fact]
    public void New_businesses_wait_for_the_administrator_on_a_web_host_where_sign_up_is_open_to_everybody()
    {
        fixture.Factory.Services.GetRequiredService<ActivityAutoSetup>().Enabled.ShouldBeFalse();
    }

    [Fact]
    public async Task The_api_reference_is_not_published_to_the_internet_by_default()
    {
        (await Client().GetAsync("/openapi/v1.json")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Client().GetStringAsync("/health/ready")).ShouldBe("Healthy"); // the host still answers
    }

    [Fact]
    public void Secrets_and_the_accounts_file_stay_in_the_data_folder_that_is_never_served()
    {
        File.Exists(Path.Combine(fixture.DataDirectory, "machine-secrets.json")).ShouldBeTrue();
        File.Exists(Path.Combine(fixture.DataDirectory, "ACCOUNTS.txt")).ShouldBeTrue();
    }

    [Fact]
    public void The_web_config_hosts_the_program_in_process_and_keeps_no_secret()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "BusinessManagementPlatform.slnx")))
        {
            directory = directory.Parent;
        }

        directory.ShouldNotBeNull();
        var config = File.ReadAllText(Path.Combine(directory.FullName, "src", "Bmp.Standalone", "web.config"));

        config.ShouldContain("AspNetCoreModuleV2");
        config.ShouldContain("hostingModel=\"inprocess\"");
        config.ShouldContain("Bmp.Standalone.exe");
        config.ShouldContain("stdoutLogEnabled=\"false\""); // a log beside the site could be fetched
        config.ShouldNotContain("Password", Case.Insensitive);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex RequestVerificationToken();
}
