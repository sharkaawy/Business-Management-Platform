using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Bmp.Domain.Common;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Bmp.Api;

/// <summary>
/// What an endpoint answers: a status, a JSON body and its content type. It is a value, not an action, so the idempotency filter can store it and
/// replay it later. Errors are ProblemDetails with the business-rule <c>code</c> and the <c>traceId</c> (Architecture §5.3).
/// </summary>
internal sealed class ApiOutcome : IResult
{
    private ApiOutcome(int status, object? body, string contentType, string? location = null)
    {
        Status = status;
        Body = body;
        ContentType = contentType;
        Location = location;
    }

    public int Status { get; }

    public object? Body { get; }

    public string ContentType { get; }

    public string? Location { get; }

    /// <summary>Not worth replaying later: the same request could succeed next time (a concurrency conflict, a busy server).</summary>
    public bool IsTransient => (Status == StatusCodes.Status409Conflict && Body is ProblemDetails { Extensions: var e } && e.TryGetValue("code", out var code) && code?.ToString() == "CONCURRENCY")
        || Status >= 500;

    public static ApiOutcome Ok(object body) => new(StatusCodes.Status200OK, body, "application/json");

    public static ApiOutcome Created(string location, object body) => new(StatusCodes.Status201Created, body, "application/json", location);

    public static ApiOutcome NoContent() => new(StatusCodes.Status204NoContent, null, "application/json");

    public static ApiOutcome Fail(Error error) => new(StatusOf(error), ProblemOf(error), "application/problem+json");

    /// <summary>A result as an outcome: the success mapper for a good one, a problem for a failed one.</summary>
    public static ApiOutcome From(Result result, Func<ApiOutcome>? success = null) =>
        result.IsFailure ? Fail(result.Error) : success?.Invoke() ?? NoContent();

    public static ApiOutcome From<T>(Result<T> result, Func<T, ApiOutcome> success) =>
        result.IsFailure ? Fail(result.Error) : success(result.Value);

    /// <summary>The business rule's HTTP status. Sign-in failures are 401; the rest follow the error type.</summary>
    internal static int StatusOf(Error error) => error.Code switch
    {
        "AUTH-1" or "AUTH-5" or "AUTH-6" => StatusCodes.Status401Unauthorized,
        _ => error.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.Concurrency => StatusCodes.Status409Conflict,
            ErrorType.BusinessRule => StatusCodes.Status422UnprocessableEntity,
            _ => StatusCodes.Status500InternalServerError,
        },
    };

    internal static ProblemDetails ProblemOf(Error error)
    {
        var status = StatusOf(error);
        ProblemDetails problem = error.Type == ErrorType.Validation && error.Details is { } details
            ? new HttpValidationProblemDetails(details.ToDictionary(d => d.Key, d => d.Value))
            : new ProblemDetails();
        problem.Status = status;
        problem.Type = $"urn:bmp:error:{error.Code}";
        problem.Title = error.Type switch
        {
            ErrorType.Validation => "The request is not valid.",
            ErrorType.NotFound => "Not found.",
            ErrorType.Forbidden => "Not allowed.",
            ErrorType.Conflict or ErrorType.Concurrency => "Conflict.",
            ErrorType.BusinessRule => "A business rule stopped this.",
            _ => "Error.",
        };
        problem.Detail = error.Message; // a resource key; clients translate it
        problem.Extensions["code"] = error.Code;
        if (error.Details is { } extra && error.Type != ErrorType.Validation)
        {
            problem.Extensions["details"] = extra;
        }

        return problem;
    }

    /// <summary>The final status, JSON text and content type, with the trace id in a problem. What gets stored for replay.</summary>
    public (int Status, string? Body, string ContentType) Materialize(HttpContext context)
    {
        if (Body is ProblemDetails problem)
        {
            problem.Extensions["traceId"] = Activity.Current?.Id ?? context.TraceIdentifier;
        }

        var options = context.RequestServices.GetRequiredService<IOptions<HttpJsonOptions>>().Value.SerializerOptions;
        return (Status, Body is null ? null : JsonSerializer.Serialize(Body, Body.GetType(), options), ContentType);
    }

    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var (status, body, contentType) = Materialize(httpContext);
        await Write(httpContext, status, body, contentType, Location, replayed: false);
    }

    internal static async Task Write(HttpContext context, int status, string? body, string contentType, string? location, bool replayed)
    {
        context.Response.StatusCode = status;
        if (location is not null)
        {
            context.Response.Headers.Location = location;
        }

        if (replayed)
        {
            context.Response.Headers["Idempotent-Replayed"] = "true";
        }

        if (body is not null)
        {
            context.Response.ContentType = contentType;
            await context.Response.Body.WriteAsync(Encoding.UTF8.GetBytes(body), context.RequestAborted);
        }
    }
}

/// <summary>An answer that was stored by the idempotency filter, written back as it was.</summary>
internal sealed class StoredOutcome(int status, string? body, string contentType, bool replayed) : IResult
{
    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        return ApiOutcome.Write(httpContext, status, body, contentType, location: null, replayed);
    }
}
