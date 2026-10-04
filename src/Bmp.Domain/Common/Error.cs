namespace Bmp.Domain.Common;

/// <summary>Maps to an HTTP status in the Api and to a page or inline message in Web (Architecture §5.3).</summary>
public enum ErrorType
{
    Validation,
    NotFound,
    Forbidden,
    Conflict,
    Concurrency,
    BusinessRule,
}

/// <summary>
/// An expected failure (AR-19). <see cref="Code"/> is the business-rule ID when one exists (<c>INV-6</c>);
/// <see cref="Message"/> is a resource key localized by the host.
/// </summary>
public sealed record Error(string Code, string Message, ErrorType Type, IReadOnlyDictionary<string, string[]>? Details = null)
{
    public static Error Validation(string code, string message, IReadOnlyDictionary<string, string[]>? details = null) =>
        new(code, message, ErrorType.Validation, details);

    /// <summary>Also used for another tenant's IDs, so existence is not leaked (ISO-3).</summary>
    public static Error NotFound(string code, string message) => new(code, message, ErrorType.NotFound);

    public static Error Forbidden(string code, string message) => new(code, message, ErrorType.Forbidden);

    public static Error Conflict(string code, string message) => new(code, message, ErrorType.Conflict);

    public static Error Concurrency(string message = "Errors.Concurrency") => new("CONCURRENCY", message, ErrorType.Concurrency);

    public static Error BusinessRule(string code, string message) => new(code, message, ErrorType.BusinessRule);
}
