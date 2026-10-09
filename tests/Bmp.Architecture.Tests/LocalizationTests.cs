using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using Bmp.Application.Abstractions;
using Bmp.Web;
using Bmp.Web.Localization;
using Microsoft.AspNetCore.Http;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Bmp.Architecture.Tests;

/// <summary>
/// UX-1: every message the Application layer can return reads in Arabic and in English, and the two resource files
/// stay in step. A new "Errors.*" key without both texts fails the build here, not in front of a customer.
/// </summary>
public sealed partial class LocalizationTests
{
    private static readonly ResourceManager Resources = new("Bmp.Web.Resources.SharedResource", typeof(SharedResource).Assembly);
    private static readonly CultureInfo Arabic = CultureInfo.GetCultureInfo("ar");

    /// <summary>Keys the code completes at run time: the Identity error code, or the action of a refused status change.</summary>
    private static readonly string[] DynamicPrefixes = ["Errors.Auth.", "Errors.Activities.Cannot"];

    private static Dictionary<string, string> Own(CultureInfo culture)
    {
        var set = Resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false)!;
        var all = new Dictionary<string, string>();
        foreach (System.Collections.DictionaryEntry entry in set)
        {
            all[(string)entry.Key] = (string)entry.Value!;
        }

        return all;
    }

    private static IEnumerable<string> KeysUsedByTheApplication()
    {
        foreach (var assembly in new[] { Il.Domain, Il.Application, Il.Infrastructure })
        {
            foreach (var type in Il.Types(assembly))
            {
                foreach (var method in type.Methods)
                {
                    foreach (var parameter in method.Parameters.Where(p => p.HasConstant && p.Constant is string))
                    {
                        yield return (string)parameter.Constant;
                    }

                    if (!method.HasBody)
                    {
                        continue;
                    }

                    foreach (var instruction in method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldstr))
                    {
                        yield return (string)instruction.Operand;
                    }
                }
            }
        }
    }

    [Fact]
    public void Every_error_key_has_an_English_and_an_Arabic_text()
    {
        var english = Own(CultureInfo.InvariantCulture);
        var arabic = Own(Arabic);
        var keys = KeysUsedByTheApplication().Where(s => s.StartsWith("Errors.", StringComparison.Ordinal) && !s.Contains(' ') && !DynamicPrefixes.Contains(s)).Distinct().ToList();

        keys.ShouldNotBeEmpty();
        keys.Where(k => !english.ContainsKey(k)).ShouldBeEmpty("English text missing");
        keys.Where(k => !arabic.ContainsKey(k)).ShouldBeEmpty("Arabic text missing");
    }

    [Theory]
    [InlineData("Errors.Activities.CannotApprove")]
    [InlineData("Errors.Activities.CannotReject")]
    [InlineData("Errors.Activities.CannotSuspend")]
    [InlineData("Errors.Activities.CannotReactivate")]
    [InlineData("Errors.Activities.CannotCancel")]
    [InlineData("Errors.Activities.CannotArchive")]
    [InlineData("Errors.Activities.CannotStartTrial")]
    [InlineData("Errors.Auth.PasswordTooShort")]
    [InlineData("Errors.Auth.PasswordRequiresDigit")]
    [InlineData("Errors.Auth.PasswordRequiresLower")]
    [InlineData("Errors.Auth.PasswordRequiresUpper")]
    public void Keys_completed_at_run_time_are_translated(string key)
    {
        Own(CultureInfo.InvariantCulture).ShouldContainKey(key);
        Own(Arabic).ShouldContainKey(key);
    }

    [Fact]
    public void The_Arabic_file_has_every_English_key_and_no_empty_text()
    {
        var english = Own(CultureInfo.InvariantCulture);
        var arabic = Own(Arabic);

        english.Keys.Where(k => !arabic.ContainsKey(k)).ShouldBeEmpty();
        arabic.Where(p => string.IsNullOrWhiteSpace(p.Value)).Select(p => p.Key).ShouldBeEmpty();
        english.Where(p => string.IsNullOrWhiteSpace(p.Value)).Select(p => p.Key).ShouldBeEmpty();
    }

    [Fact]
    public void A_translation_keeps_the_placeholders_of_the_original()
    {
        var english = Own(CultureInfo.InvariantCulture);
        var arabic = Own(Arabic);

        static string Slots(string text) => string.Join(",", Placeholder().Matches(text).Select(m => m.Value).OrderBy(v => v, StringComparer.Ordinal));

        english.Where(p => arabic.TryGetValue(p.Key, out var ar) && Slots(ar) != Slots(p.Value)).Select(p => p.Key).ShouldBeEmpty();
    }

    [Fact]
    public void Module_role_and_country_names_are_translated()
    {
        var arabic = Own(Arabic);
        foreach (var prefix in new[] { "Modules.", "Roles.", "Countries." })
        {
            arabic.Keys.Count(k => k.StartsWith(prefix, StringComparison.Ordinal)).ShouldBeGreaterThan(0);
        }
    }

    [Theory]
    [InlineData("ar", "ar")]
    [InlineData("ar-OM", "ar")]
    [InlineData("EN-gb", "en")]
    [InlineData("en", "en")]
    [InlineData("fr", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Language_codes_are_reduced_to_one_of_ours(string? input, string? expected) =>
        CultureSetup.Normalize(input).ShouldBe(expected);

    [Theory]
    [InlineData("ar", "en-US,en;q=0.9", "en", "ar")]
    [InlineData(null, "en-US,en;q=0.9", "ar-OM", "ar")]
    [InlineData(null, "en-US,en;q=0.9", null, "en")]
    [InlineData(null, "fr,ar;q=0.5", null, "ar")]
    [InlineData(null, null, null, "ar")]
    public async Task The_language_comes_from_the_cookie_then_the_member_then_the_browser_then_Arabic(string? cookie, string? acceptLanguage, string? claim, string expected)
    {
        var context = new DefaultHttpContext();
        if (cookie is not null)
        {
            context.Request.Headers.Cookie = $"{CultureSetup.CookieName}={Uri.EscapeDataString($"c=en-US|uic={cookie}")}";
        }

        if (acceptLanguage is not null)
        {
            context.Request.Headers.AcceptLanguage = acceptLanguage;
        }

        if (claim is not null)
        {
            context.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim(BmpClaims.Culture, claim)], "test"));
        }

        var provider = CultureSetup.Options().RequestCultureProviders.Single();
        var result = await provider.DetermineProviderCultureResult(context);

        result!.UICultures.Single().Value.ShouldBe(expected);
    }

    [GeneratedRegex(@"\{\d+(:[^}]*)?\}")]
    private static partial Regex Placeholder();
}
