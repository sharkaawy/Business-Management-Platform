using System.Text.Json;
using System.Text.RegularExpressions;
using Bmp.Application.Abstractions;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace Bmp.Api;

/// <summary>
/// Architecture §8: <c>Idempotency-Key</c> on invoice issue and payment creation. The key is required. The first request with a key does the work and its
/// answer is stored; the same request again (a client retrying after a timeout) gets that answer back with <c>Idempotent-Replayed: true</c> and does
/// nothing twice. The same key with a different request or on another operation is refused (422); a repeat that arrives while the first is still
/// running is told to wait (409). An answer that could differ next time (a concurrency conflict) is not kept, so a retry may succeed.
/// </summary>
internal sealed partial class IdempotencyFilter(IIdempotencyStore store, ITenantContext tenant, IOptions<JsonOptions> json) : IEndpointFilter
{
    public const string HeaderName = "Idempotency-Key";

    [GeneratedRegex("^[A-Za-z0-9._:-]{8,100}$")]
    private static partial Regex ValidKey();

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var http = context.HttpContext;
        var key = http.Request.Headers[HeaderName].ToString();
        if (!ValidKey().IsMatch(key))
        {
            return ApiOutcome.Fail(Error.Validation("IDEM-1", "Errors.Idempotency.KeyRequired", new Dictionary<string, string[]> { [HeaderName] = ["Errors.Idempotency.KeyInvalid"] }));
        }

        if (!tenant.HasTenant)
        {
            return ApiOutcome.Fail(Error.Forbidden("ROL-6", "Errors.Forbidden"));
        }

        var route = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? http.Request.Path.Value ?? string.Empty;
        var endpoint = $"{http.Request.Method} {route}";

        // The request is what the caller sent: the body and the route values (which invoice), read from the bound arguments.
        var request = context.Arguments.Where(a => a is Guid || a?.GetType().Namespace == "Bmp.Contracts").ToList();
        var text = JsonSerializer.Serialize(request, json.Value.SerializerOptions);

        var decision = await store.BeginAsync(key, endpoint, text, http.RequestAborted);
        switch (decision.Outcome)
        {
            case IdempotencyOutcome.Mismatch:
                return ApiOutcome.Fail(Error.BusinessRule("IDEM-2", "Errors.Idempotency.KeyReused"));
            case IdempotencyOutcome.InProgress:
                return ApiOutcome.Fail(Error.Conflict("IDEM-3", "Errors.Idempotency.InProgress"));
            case IdempotencyOutcome.Replay:
                return new StoredOutcome(decision.Stored!.Status, decision.Stored.Body, decision.Stored.ContentType ?? "application/json", replayed: true);
        }

        try
        {
            var result = await next(context);
            if (result is not ApiOutcome outcome)
            {
                await store.AbandonAsync(decision.RecordId, CancellationToken.None);
                return result;
            }

            if (outcome.IsTransient)
            {
                await store.AbandonAsync(decision.RecordId, CancellationToken.None);
                return outcome;
            }

            var (status, body, contentType) = outcome.Materialize(http);
            await store.CompleteAsync(decision.RecordId, status, body, contentType, CancellationToken.None);
            return outcome;
        }
        catch
        {
            // The work did not finish (a crash, a dropped connection): free the key so the client can send the request again.
            await store.AbandonAsync(decision.RecordId, CancellationToken.None);
            throw;
        }
    }
}
