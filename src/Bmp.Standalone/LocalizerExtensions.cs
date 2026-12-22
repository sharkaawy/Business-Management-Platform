using System.Text;
using Microsoft.Extensions.Localization;

namespace Bmp.Standalone;

public static class LocalizerExtensions
{
    /// <summary>
    /// The text of an enum value (a status, a type, a reason) in the language of the page: the resource <c>Enum.&lt;Type&gt;.&lt;Value&gt;</c>, and when
    /// there is none the value's own name in words ("PartiallyPaid" becomes "Partially paid"), so a new value is never shown as a bare code.
    /// A string is looked up as it is.
    /// </summary>
    public static string Enum(this IStringLocalizer localizer, object? value)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        switch (value)
        {
            case null:
                return string.Empty;
            case string text:
                {
                    var found = localizer[text];
                    return found.ResourceNotFound ? text : found.Value;
                }

            default:
                {
                    var name = value.ToString() ?? string.Empty;
                    var found = localizer[$"Enum.{value.GetType().Name}.{name}"];
                    return found.ResourceNotFound ? Words(name) : found.Value;
                }
        }
    }

    /// <summary>A record's name in the language of the page: the Arabic name on an Arabic page when there is one, the English name otherwise.</summary>
    public static string Name(this IStringLocalizer localizer, string name, string? nameAr)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" && !string.IsNullOrWhiteSpace(nameAr) ? nameAr : name;
    }

    private static string Words(string name)
    {
        var text = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]))
            {
                text.Append(' ').Append(char.ToLowerInvariant(name[i]));
            }
            else
            {
                text.Append(name[i]);
            }
        }

        return text.ToString();
    }
}
