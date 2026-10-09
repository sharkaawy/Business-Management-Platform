using Bmp.Application.Abstractions;
using Bmp.Application.Finance;

namespace Bmp.Api;

/// <summary>
/// The provider-facing webhook route (OPY-2..5). It is anonymous on purpose: the provider cannot sign in. What protects it is the signature,
/// checked against the owning Activity's webhook secret before anything is applied. The body is read as raw text, size-capped, and never logged.
/// </summary>
internal static class WebhookEndpoints
{
    /// <summary>A webhook is a few hundred bytes. Anything near this is not one.</summary>
    internal const int MaxBodyBytes = 64 * 1024;

    public static void MapWebhooks(this IEndpointRouteBuilder routes)
    {
        routes.MapPost("/webhooks/{gateway}", HandleAsync).AllowAnonymous().RequireRateLimiting(ApiSetup.WebhookPolicy);
    }

    internal static int StatusFor(WebhookOutcome outcome) => outcome switch
    {
        // The provider retries anything that is not 2xx, so everything we have dealt with (even by deferring) is acknowledged.
        WebhookOutcome.Processed or WebhookOutcome.Duplicate or WebhookOutcome.Deferred or WebhookOutcome.ManualReview => StatusCodes.Status200OK,
        WebhookOutcome.UnknownGateway => StatusCodes.Status404NotFound,
        _ => StatusCodes.Status400BadRequest,
    };

    private static async Task<IResult> HandleAsync(string gateway, HttpContext context, PaymentWebhookProcessor processor, CancellationToken cancellationToken)
    {
        if (context.Request.ContentLength is > MaxBodyBytes)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        string body;
        using (var reader = new StreamReader(context.Request.Body, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true))
        {
            var buffer = new char[MaxBodyBytes + 1];
            var read = await reader.ReadBlockAsync(buffer, cancellationToken);
            if (read > MaxBodyBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            body = new string(buffer, 0, read);
        }

        var headers = context.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);

        // The writes this makes are the system's, not a signed-in user's.
        context.Items[Actors.SystemRequestItem] = true;
        var result = await processor.ProcessAsync(gateway.ToUpperInvariant(), body, headers, cancellationToken);
        return Results.StatusCode(StatusFor(result.Outcome));
    }
}
