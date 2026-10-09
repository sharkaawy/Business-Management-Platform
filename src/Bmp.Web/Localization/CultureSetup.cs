using System.Globalization;
using Bmp.Application.Abstractions;
using Microsoft.AspNetCore.Localization;

namespace Bmp.Web.Localization;

/// <summary>
/// The languages of the screens (UX-1): Arabic and English. Numbers and dates keep one fixed format so a typed amount
/// means the same in both languages; only the text and the direction change.
/// </summary>
public static class CultureSetup
{
    public const string CookieName = "bmp-culture";

    public static readonly string[] Languages = ["ar", "en"];

    /// <summary>The language used when nothing else says which one the person wants.</summary>
    public const string DefaultLanguage = "ar";

    private static readonly CultureInfo Formatting = CultureInfo.GetCultureInfo("en-US");

    public static RequestLocalizationOptions Options()
    {
        var options = new RequestLocalizationOptions
        {
            DefaultRequestCulture = new RequestCulture(Formatting, CultureInfo.GetCultureInfo(DefaultLanguage)),
            SupportedCultures = [Formatting],
            SupportedUICultures = [.. Languages.Select(CultureInfo.GetCultureInfo)],
            ApplyCurrentCultureToResponseHeaders = true,
        };
        options.RequestCultureProviders.Clear();
        options.RequestCultureProviders.Add(new BmpCultureProvider());
        return options;
    }

    /// <summary>"ar-OM" and "ar" are Arabic, "en-GB" is English; anything else is not one of ours.</summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var language = value.Split(['-', '_', ';', ','], 2)[0].Trim().ToLowerInvariant();
        return Languages.Contains(language) ? language : null;
    }

    public static string CookieValue(string language) => CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(Formatting, CultureInfo.GetCultureInfo(language)));

    /// <summary>Order: the choice made on the language button (cookie), the member's saved language (claim), the browser, then Arabic.</summary>
    private sealed class BmpCultureProvider : RequestCultureProvider
    {
        public override Task<ProviderCultureResult?> DetermineProviderCultureResult(HttpContext httpContext)
        {
            var language = FromCookie(httpContext)
                ?? Normalize(httpContext.User.FindFirst(BmpClaims.Culture)?.Value)
                ?? FromBrowser(httpContext)
                ?? DefaultLanguage;
            return Task.FromResult<ProviderCultureResult?>(new ProviderCultureResult(Formatting.Name, language));
        }

        private static string? FromCookie(HttpContext httpContext) =>
            Normalize(CookieRequestCultureProvider.ParseCookieValue(httpContext.Request.Cookies[CookieName] ?? string.Empty)?.UICultures.FirstOrDefault().Value);

        private static string? FromBrowser(HttpContext httpContext) =>
            httpContext.Request.GetTypedHeaders().AcceptLanguage
                .OrderByDescending(l => l.Quality ?? 1)
                .Select(l => Normalize(l.Value.Value))
                .FirstOrDefault(l => l is not null);
    }
}
