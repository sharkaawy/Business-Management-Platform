using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bmp.Application.Abstractions;
using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Finance;
using Bmp.Application.Modules;
using Bmp.Application.Purchasing;
using Bmp.Contracts;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Platform;
using Bmp.Infrastructure.Identity;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>Phase 10: the real Api host over a test database. Sign-in and tokens, ProblemDetails, the permission matrix of the endpoints, paging, idempotency, rate limiting.</summary>
public sealed class ApiTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private const string Password = "Correct-Horse-9";
    private static readonly DateOnly Day = new(2026, 10, 7);

    private readonly HostHarness _host = new(fixture.ConnectionString);
    private readonly List<WebApplicationFactory<Program>> _factories = [];

    public void Dispose()
    {
        _host.Dispose();
        foreach (var factory in _factories)
        {
            factory.Dispose();
        }
    }

    // ---- sign-in and tokens -------------------------------------------------------------------------------------------

    [Fact]
    public async Task Signing_in_gives_tokens_and_the_access_token_opens_the_api()
    {
        var api = Api();
        var s = await Setup(api);

        var token = await SignIn(api, s.OwnerEmail);

        token.AccessToken.ShouldNotBeNullOrWhiteSpace();
        token.RefreshToken.ShouldNotBeNullOrWhiteSpace();
        token.BusinessId.ShouldBe(s.Activity);
        var me = await Get(api, "/api/v1/me", token.AccessToken);
        me.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Json(me))["businessId"]!.GetValue<Guid>().ShouldBe(s.Activity);
    }

    [Fact]
    public async Task Wrong_credentials_answer_401_with_one_message_for_every_cause_and_five_failures_lock_the_account()
    {
        var api = Api();
        var s = await Setup(api);

        var wrong = await Post(api, "/api/v1/auth/token", new SignInRequest(s.OwnerEmail, "Not-the-password-1"));
        var unknown = await Post(api, "/api/v1/auth/token", new SignInRequest("nobody@test.local", "Whatever-pass-1"));

        wrong.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        unknown.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await Json(wrong))["code"]!.GetValue<string>().ShouldBe("AUTH-1");
        (await Json(wrong))["detail"]!.GetValue<string>().ShouldBe((await Json(unknown))["detail"]!.GetValue<string>()); // nothing tells an unknown user from a wrong password

        for (var i = 0; i < 5; i++)
        {
            await Post(api, "/api/v1/auth/token", new SignInRequest(s.OwnerEmail, "Not-the-password-1"));
        }

        var locked = await Post(api, "/api/v1/auth/token", new SignInRequest(s.OwnerEmail, Password));
        locked.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await Json(locked))["code"]!.GetValue<string>().ShouldBe("AUTH-2");
    }

    [Fact]
    public async Task A_refresh_token_works_once_and_showing_a_used_one_again_cuts_the_whole_chain()
    {
        var api = Api();
        var s = await Setup(api);
        var first = await SignIn(api, s.OwnerEmail);

        var second = await Post(api, "/api/v1/auth/refresh", new RefreshRequest(first.RefreshToken));
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
        var next = (await second.Content.ReadFromJsonAsync<TokenResponse>(Options))!;
        next.RefreshToken.ShouldNotBe(first.RefreshToken);
        (await Get(api, "/api/v1/me", next.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var reused = await Post(api, "/api/v1/auth/refresh", new RefreshRequest(first.RefreshToken));
        reused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await Json(reused))["code"]!.GetValue<string>().ShouldBe("AUTH-6");
        (await Post(api, "/api/v1/auth/refresh", new RefreshRequest(next.RefreshToken))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized); // the newer one is gone too

        (await Post(api, "/api/v1/auth/refresh", new RefreshRequest("not-a-token"))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token_and_a_refresh_can_switch_business_only_into_one_the_user_belongs_to()
    {
        var api = Api();
        var s = await Setup(api);
        var other = await Setup(api);
        var token = await SignIn(api, s.OwnerEmail);

        (await Post(api, "/api/v1/auth/refresh", new RefreshRequest(token.RefreshToken, other.Activity))).StatusCode.ShouldBe(HttpStatusCode.NotFound); // not a member (ISO-3)
        var again = await SignIn(api, s.OwnerEmail);
        (await Post(api, "/api/v1/auth/logout", new LogoutRequest(again.RefreshToken))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Post(api, "/api/v1/auth/refresh", new RefreshRequest(again.RefreshToken))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await Post(api, "/api/v1/auth/logout", new LogoutRequest("never-existed"))).StatusCode.ShouldBe(HttpStatusCode.NoContent); // nothing to learn from it
    }

    [Fact]
    public async Task No_token_a_tampered_token_and_an_expired_token_are_all_401_problems()
    {
        var api = Api();
        var s = await Setup(api);
        var token = await SignIn(api, s.OwnerEmail);

        var anonymous = await api.CreateClient().GetAsync("/api/v1/me");
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var tampered = await Get(api, "/api/v1/me", token.AccessToken[..^3] + "abc");
        tampered.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var shortLived = Api(("Jwt:AccessMinutes", "-5"));
        var expired = await SignIn(shortLived, s.OwnerEmail);
        (await Get(shortLived, "/api/v1/me", expired.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var other = Api(("Jwt:SigningKey", "another-signing-key-another-signing-key-1"));
        (await Get(other, "/api/v1/me", token.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized); // signed by a different key
    }

    // ---- problem details ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Every_error_is_a_problem_with_the_business_code_and_a_trace_id()
    {
        var api = Api();
        var s = await Setup(api);
        var token = (await SignIn(api, s.OwnerEmail)).AccessToken;

        var missing = await Get(api, $"/api/v1/sales-invoices/{Guid.NewGuid()}", token);
        var invalid = await Post(api, "/api/v1/sales-invoices", new CreateSalesInvoiceRequest(s.Branch, s.Customer, []), token);
        var nowhere = await Get(api, "/api/v1/nothing-here", token);
        var anonymous = await api.CreateClient().GetAsync("/api/v1/me");

        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        missing.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await Json(missing);
        problem["code"]!.GetValue<string>().ShouldBe("INV-1");
        problem["traceId"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        problem["status"]!.GetValue<int>().ShouldBe(404);
        invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await Json(invalid))["errors"].ShouldNotBeNull(); // validation problems carry the field errors
        nowhere.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Json(nowhere))["traceId"].ShouldNotBeNull();
        (await Json(anonymous))["traceId"].ShouldNotBeNull();
    }

    // ---- the permission matrix of the endpoints -----------------------------------------------------------------------

    [Fact]
    public async Task Every_endpoint_has_a_policy_or_is_explicitly_anonymous()
    {
        var api = Api();
        await Setup(api);
        var anonymous = new[] { "/health/live", "/health/ready", "/openapi/{documentName}.json", "/webhooks/{gateway}", "/api/v1/auth/token", "/api/v1/auth/refresh", "/api/v1/auth/logout" };
        var endpoints = api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        endpoints.ShouldNotBeEmpty();

        foreach (var endpoint in endpoints)
        {
            var pattern = endpoint.RoutePattern.RawText!;
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            {
                anonymous.ShouldContain(pattern, $"{pattern} is open to anyone; add it to the allowlist on purpose");
                continue;
            }

            endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().ShouldNotBeEmpty($"{pattern} has no authorization");
            if (pattern.StartsWith("/api/v1/", StringComparison.Ordinal) && !pattern.StartsWith("/api/v1/me", StringComparison.Ordinal))
            {
                endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Any(a => a.Policy?.StartsWith("perm:", StringComparison.Ordinal) == true)
                    .ShouldBeTrue($"{pattern} must name the permission it needs");
            }
        }
    }

    [Fact]
    public async Task Each_role_reaches_exactly_the_endpoints_the_matrix_grants_it()
    {
        var api = Api();
        var s = await Setup(api);

        // A disabled module answers 403 too (MODULE_DISABLED), which this matrix would read as "the role is denied".
        // Online payments is not in the trial plan, so it is switched on to leave permissions as the only thing that can say no.
        (await _host.Run<EnableModuleCommand, Result>(Guid.NewGuid(), new EnableModuleCommand(s.Activity, ModuleCodes.OnlinePayments, "Test", true), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var tokens = new Dictionary<string, string>();
        foreach (var role in SystemRoles.All.Select(r => r.Key))
        {
            var email = role == SystemRoles.Owner ? s.OwnerEmail : await AddMember(api, s.Activity, role);
            tokens[role] = (await SignIn(api, email)).AccessToken;
        }

        var wrong = new List<string>();
        var endpoints = api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/v1/", StringComparison.Ordinal))
            .Select(e => (Pattern: e.RoutePattern.RawText!, Method: e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.First(), Policy: e.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy).FirstOrDefault(p => p?.StartsWith("perm:", StringComparison.Ordinal) == true)))
            .Where(e => e.Policy is not null)
            .ToList();
        endpoints.Count.ShouldBeGreaterThan(8);

        foreach (var (pattern, method, policy) in endpoints)
        {
            var permission = policy![5..];
            foreach (var (role, token) in tokens)
            {
                var expected = SystemRoles.All.Single(r => r.Key == role).Permissions.Contains(permission);
                var url = System.Text.RegularExpressions.Regex.Replace(pattern, "\\{[^}]+\\}", Guid.NewGuid().ToString());
                if (pattern.EndsWith("/tax", StringComparison.Ordinal))
                {
                    url += "?from=2026-10-01&to=2026-10-31";
                }

                using var request = new HttpRequestMessage(new HttpMethod(method), url);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
                if (method == "POST")
                {
                    request.Content = JsonContent.Create(new { });
                }

                using var response = await api.CreateClient().SendAsync(request);
                var allowed = response.StatusCode != HttpStatusCode.Forbidden;
                if (allowed != expected)
                {
                    wrong.Add($"{method} {pattern} x {role}: expected {(expected ? "allow" : "deny")} ({permission}) but got {(int)response.StatusCode}");
                }
            }
        }

        wrong.ShouldBeEmpty();
    }

    [Fact]
    public async Task Each_endpoint_names_the_same_permission_as_the_handler_behind_it()
    {
        // The endpoint policy and the handler attribute are two copies of one rule; they must not drift apart.
        var handlers = typeof(Bmp.Application.DependencyInjection).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.GetCustomAttributes(typeof(RequiresPermissionAttribute), false).Length > 0)
            .ToDictionary(
                t => t.GetInterfaces().Single(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(Bmp.Application.Abstractions.Messaging.IHandler<,>)).GetGenericArguments()[0],
                t => ((RequiresPermissionAttribute)t.GetCustomAttributes(typeof(RequiresPermissionAttribute), false)[0]).Permission);

        var api = Api();
        await Setup(api);

        // Every v1 endpoint takes the handler it calls as a parameter; its request type names the permission the policy must carry (B-21: no hand-kept table).
        var checkedCount = 0;
        foreach (var endpoint in api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                     .Where(e => e.RoutePattern.RawText!.StartsWith("/api/v1/", StringComparison.Ordinal)))
        {
            var route = $"{endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.First()} {endpoint.RoutePattern.RawText!.TrimEnd('/')}";
            var handler = endpoint.Metadata.GetMetadata<System.Reflection.MethodInfo>()!.GetParameters()
                .Select(p => p.ParameterType)
                .FirstOrDefault(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Bmp.Application.Abstractions.Messaging.IHandler<,>));
            if (handler is null)
            {
                continue; // sign-in, /me and the like call no handler
            }

            var request = handler.GetGenericArguments()[0];
            handlers.ShouldContainKey(request, route);
            var policy = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy).FirstOrDefault(p => p?.StartsWith("perm:", StringComparison.Ordinal) == true);
            policy.ShouldBe("perm:" + handlers[request], route);
            checkedCount++;
        }

        checkedCount.ShouldBeGreaterThan(100);
    }

    // ---- the rest of the surface (backlog B-21) -----------------------------------------------------------------------

    [Fact]
    public async Task Reference_lists_and_the_stock_check_answer_as_pages_and_a_customer_can_be_created_and_changed()
    {
        var api = Api();
        var s = await Setup(api);
        var token = (await SignIn(api, s.OwnerEmail)).AccessToken;

        foreach (var url in new[] { "/api/v1/branches", "/api/v1/warehouses", "/api/v1/taxes", "/api/v1/units", "/api/v1/exemption-reasons", "/api/v1/financial-accounts", "/api/v1/categories", $"/api/v1/stock/on-hand?warehouseId={s.Warehouse}" })
        {
            var response = await Get(api, url, token);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, url);
            (await Json(response))["items"]!.AsArray().ShouldNotBeNull(url);
        }

        var onHand = await Json(await Get(api, $"/api/v1/stock/on-hand?warehouseId={s.Warehouse}&productId={s.Product}", token));
        onHand["totalCount"]!.GetValue<int>().ShouldBe(1);

        var created = await Post(api, "/api/v1/customers", new SaveCustomerRequest(new PartyRequest("API-C1", "Api Customer"), "Business", 500m), token);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var id = (await Json(created))["id"]!.GetValue<Guid>();
        (await Send(api, HttpMethod.Put, $"/api/v1/customers/{id}", new SaveCustomerRequest(new PartyRequest("API-C1", "Api Customer Renamed"), "Business", 800m), token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Json(await Get(api, $"/api/v1/customers/{id}", token)))["name"]!.GetValue<string>().ShouldBe("Api Customer Renamed");
        (await Post(api, "/api/v1/customers", new SaveCustomerRequest(new PartyRequest("API-C1", "Same code again")), token)).StatusCode.ShouldBe(HttpStatusCode.Conflict); // MST code rule, through the same handler
    }

    [Fact]
    public async Task A_draft_invoice_can_be_revised_noted_and_deleted_and_an_issued_one_can_be_cancelled_with_a_reason()
    {
        var api = Api();
        var s = await Setup(api);
        var token = (await SignIn(api, s.OwnerEmail)).AccessToken;

        var draft = await Draft(api, s, token);
        var revise = new ReviseSalesInvoiceRequest(Day, Day.AddDays(10), [new SalesInvoiceLineRequest(s.Product, null, s.Unit, 3m, TaxId: s.Vat)], s.Warehouse, "First");
        (await Send(api, HttpMethod.Put, $"/api/v1/sales-invoices/{draft}", revise, token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Json(await Get(api, $"/api/v1/sales-invoices/{draft}", token)))["lines"]!.AsArray()[0]!["quantity"]!.GetValue<decimal>().ShouldBe(3m);
        (await Send(api, HttpMethod.Delete, $"/api/v1/sales-invoices/{draft}", null, token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Get(api, $"/api/v1/sales-invoices/{draft}", token)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var issued = await IssuedInvoice(api, s, token);
        (await Send(api, HttpMethod.Put, $"/api/v1/sales-invoices/{issued}/notes", new NotesRequest("Delivered"), token)).StatusCode.ShouldBe(HttpStatusCode.NoContent); // the one change INV-4 allows
        (await Post(api, $"/api/v1/sales-invoices/{issued}/cancel", new ReasonRequest(null), token, Guid.NewGuid().ToString("N"))).IsSuccessStatusCode.ShouldBeFalse(); // INV-6: a reason is mandatory
        (await Post(api, $"/api/v1/sales-invoices/{issued}/cancel", new ReasonRequest("Wrong customer"), token, Guid.NewGuid().ToString("N"))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Json(await Get(api, $"/api/v1/sales-invoices/{issued}", token)))["status"]!.GetValue<string>().ShouldBe("Cancelled");
    }

    [Fact]
    public async Task A_sales_return_goes_from_draft_to_posted_through_the_api_and_the_posting_takes_an_idempotency_key()
    {
        var api = Api();
        var s = await Setup(api);
        var token = (await SignIn(api, s.OwnerEmail)).AccessToken;
        var invoice = await IssuedInvoice(api, s, token);

        var lines = await Json(await Get(api, $"/api/v1/sales-invoices/{invoice}/returnable-lines", token));
        var item = lines.AsArray()[0]!["itemId"]!.GetValue<Guid>();
        var made = await Post(api, "/api/v1/sales-returns", new CreateSalesReturnRequest(invoice, [new SalesReturnLineRequest(item, 1m)], s.Warehouse, Day, "Customer changed mind"), token);
        made.StatusCode.ShouldBe(HttpStatusCode.Created, await made.Content.ReadAsStringAsync());
        var id = (await Json(made))["id"]!.GetValue<Guid>();

        (await Post(api, $"/api/v1/sales-returns/{id}/post", new { }, token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest); // no Idempotency-Key
        (await Post(api, $"/api/v1/sales-returns/{id}/post", new { }, token, Guid.NewGuid().ToString("N"))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Json(await Get(api, $"/api/v1/sales-returns/{id}", token)))["status"]!.GetValue<string>().ShouldBe("Posted");
    }

    [Fact]
    public async Task An_enum_that_is_not_one_of_the_names_is_a_400_that_names_the_field()
    {
        var api = Api();
        var s = await Setup(api);
        var token = (await SignIn(api, s.OwnerEmail)).AccessToken;

        foreach (var reason in new[] { "Nonsense", "7", "" })
        {
            var response = await Post(api, "/api/v1/stock-adjustments", new CreateAdjustmentRequest(s.Warehouse, reason, [new StockLineRequest(s.Product, s.Unit, -1m)]), token);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, reason);
            (await Json(response))["errors"]!["Reason"].ShouldNotBeNull(reason);
        }

        (await Post(api, "/api/v1/stock-adjustments", new CreateAdjustmentRequest(s.Warehouse, "damage", [new StockLineRequest(s.Product, s.Unit, -1m)]), token))
            .StatusCode.ShouldBe(HttpStatusCode.Created); // the name is not case sensitive (a damage is a loss, so the line takes stock out; an increase would need a unit cost, STK-7)
    }

    [Fact]
    public async Task B_19_documents_are_paged_in_sql_so_pages_never_overlap_and_the_total_is_the_whole_list()
    {
        var api = Api();
        var s = await Setup(api);
        var token = (await SignIn(api, s.OwnerEmail)).AccessToken;
        var made = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            made.Add(await Draft(api, s, token)); // five drafts created one after another
        }

        var seen = new List<Guid>();
        var sizes = new List<int>();
        var flags = new List<bool>();
        foreach (var number in new[] { 1, 2, 3 })
        {
            var page = await Json(await Get(api, $"/api/v1/sales-invoices?page={number}&pageSize=2", token));
            var items = page["items"]!.AsArray();
            sizes.Add(items.Count);
            flags.Add(page["hasNext"]!.GetValue<bool>());
            seen.AddRange(items.Select(i => i!["id"]!.GetValue<Guid>()));
            page["totalCount"]!.GetValue<int>().ShouldBe(5);
            page["totalPages"]!.GetValue<int>().ShouldBe(3);
        }

        sizes.ShouldBe([2, 2, 1]);
        flags.ShouldBe([true, true, false]);
        seen.Distinct().Count().ShouldBe(5); // no invoice twice, none skipped
        seen.OrderBy(x => x).ShouldBe(made.OrderBy(x => x));

        var beyond = await Json(await Get(api, "/api/v1/sales-invoices?page=9&pageSize=2", token));
        (beyond["items"]!.AsArray().Count, beyond["totalCount"]!.GetValue<int>()).ShouldBe((0, 5));

        // The filter is applied before the page is cut: only issued ones, one per page.
        await Post(api, $"/api/v1/sales-invoices/{made[0]}/issue", new { }, token, Guid.NewGuid().ToString("N"));
        var issued = await Json(await Get(api, "/api/v1/sales-invoices?status=Issued&pageSize=1", token));
        (issued["items"]!.AsArray().Count, issued["totalCount"]!.GetValue<int>()).ShouldBe((1, 1));
    }

    // ---- paging -------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Lists_page_with_page_and_page_size_and_clamp_silly_values()
    {
        var api = Api();
        var s = await Setup(api, extraCustomers: 3); // Zed + 3 more = 4
        var token = (await SignIn(api, s.OwnerEmail)).AccessToken;

        var second = await Json(await Get(api, "/api/v1/customers?page=2&pageSize=3", token));
        var big = await Json(await Get(api, "/api/v1/customers?pageSize=5000", token));
        var zero = await Json(await Get(api, "/api/v1/customers?page=0&pageSize=0", token));

        (second["items"]!.AsArray().Count, second["totalCount"]!.GetValue<int>(), second["totalPages"]!.GetValue<int>(), second["hasNext"]!.GetValue<bool>()).ShouldBe((1, 4, 2, false));
        big["pageSize"]!.GetValue<int>().ShouldBe(100);
        (zero["page"]!.GetValue<int>(), zero["pageSize"]!.GetValue<int>()).ShouldBe((1, 25));
    }

    // ---- idempotency --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_payment_sent_twice_with_one_key_is_created_once_and_the_repeat_gets_the_same_answer()
    {
        var api = Api();
        var s = await Setup(api);
        var token = (await SignIn(api, s.OwnerEmail)).AccessToken;
        var invoice = await IssuedInvoice(api, s, token);
        var body = new ReceivePaymentRequest(s.Customer, s.Branch, s.Cash, "Cash", 10m, Day, Allocations: [new AllocationRequest(invoice, 10m)]);
        var key = Guid.NewGuid().ToString("N");

        var first = await Post(api, "/api/v1/payments/receipts", body, token, key);
        var repeat = await Post(api, "/api/v1/payments/receipts", body, token, key);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        repeat.StatusCode.ShouldBe(HttpStatusCode.Created);
        repeat.Headers.Contains("Idempotent-Replayed").ShouldBeTrue();
        first.Headers.Contains("Idempotent-Replayed").ShouldBeFalse();
        (await Json(repeat))["id"]!.GetValue<Guid>().ShouldBe((await Json(first))["id"]!.GetValue<Guid>());
        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<Payment>().CountAsync()).ShouldBe(1);
        (await db.Set<PaymentAllocation>().ToListAsync()).Sum(a => a.Amount.Amount).ShouldBe(10m);
    }

    [Fact]
    public async Task The_same_key_for_a_different_request_is_refused_and_a_missing_or_malformed_key_is_a_400()
    {
        var api = Api();
        var s = await Setup(api);
        var token = (await SignIn(api, s.OwnerEmail)).AccessToken;
        var key = Guid.NewGuid().ToString("N");
        await Post(api, "/api/v1/payments/receipts", new ReceivePaymentRequest(s.Customer, s.Branch, s.Cash, "Cash", 10m, Day), token, key);

        var different = await Post(api, "/api/v1/payments/receipts", new ReceivePaymentRequest(s.Customer, s.Branch, s.Cash, "Cash", 11m, Day), token, key);
        var elsewhere = await Post(api, "/api/v1/payments/disbursements", new DisbursePaymentRequest(s.Supplier, s.Branch, s.Cash, "Cash", 10m, Day), token, key);
        var none = await Post(api, "/api/v1/payments/receipts", new ReceivePaymentRequest(s.Customer, s.Branch, s.Cash, "Cash", 10m, Day), token, key: null);
        var bad = await Post(api, "/api/v1/payments/receipts", new ReceivePaymentRequest(s.Customer, s.Branch, s.Cash, "Cash", 10m, Day), token, "no spaces allowed!");

        different.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await Json(different))["code"]!.GetValue<string>().ShouldBe("IDEM-2");
        elsewhere.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        none.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await Json(none))["code"]!.GetValue<string>().ShouldBe("IDEM-1");
        bad.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<Payment>().CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Many_parallel_requests_with_one_key_make_one_payment()
    {
        var api = Api();
        var s = await Setup(api);
        var token = (await SignIn(api, s.OwnerEmail)).AccessToken;
        var body = new ReceivePaymentRequest(s.Customer, s.Branch, s.Cash, "Cash", 10m, Day);
        var key = Guid.NewGuid().ToString("N");

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Post(api, "/api/v1/payments/receipts", body, token, key)));

        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.Created || r.StatusCode == HttpStatusCode.Conflict);
        responses.Count(r => r.StatusCode == HttpStatusCode.Created && !r.Headers.Contains("Idempotent-Replayed")).ShouldBe(1);
        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<Payment>().CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Issuing_an_invoice_twice_with_one_key_numbers_it_once_and_a_new_key_is_refused_by_the_rule()
    {
        var api = Api();
        var s = await Setup(api);
        var token = (await SignIn(api, s.OwnerEmail)).AccessToken;
        var draft = await Draft(api, s, token);
        var key = Guid.NewGuid().ToString("N");

        var first = await Post(api, $"/api/v1/sales-invoices/{draft}/issue", new { }, token, key);
        var repeat = await Post(api, $"/api/v1/sales-invoices/{draft}/issue", new { }, token, key);
        var fresh = await Post(api, $"/api/v1/sales-invoices/{draft}/issue", new { }, token, Guid.NewGuid().ToString("N"));

        first.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        repeat.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        repeat.Headers.Contains("Idempotent-Replayed").ShouldBeTrue();
        fresh.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity); // already issued: the rule answers, not the key
        var invoice = await Json(await Get(api, $"/api/v1/sales-invoices/{draft}", token));
        invoice["displayNumber"]!.GetValue<string>().ShouldBe("INV-000001");
        invoice["status"]!.GetValue<string>().ShouldBe("Issued");
    }

    [Fact]
    public async Task A_rule_failure_is_kept_and_replayed_with_its_key()
    {
        var api = Api();
        var s = await Setup(api);
        var token = (await SignIn(api, s.OwnerEmail)).AccessToken;
        var key = Guid.NewGuid().ToString("N");

        // A request refused by a rule gets the same refusal again: it is deterministic. (A concurrency conflict is not kept, so a retry may succeed.)
        var rule = new ReceivePaymentRequest(s.Customer, s.Branch, s.Cash, "Cash", 10m, new DateOnly(2099, 1, 1));
        var first = await Post(api, "/api/v1/payments/receipts", rule, token, key);
        var repeat = await Post(api, "/api/v1/payments/receipts", rule, token, key);

        first.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        repeat.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        repeat.Headers.Contains("Idempotent-Replayed").ShouldBeTrue();
    }

    [Fact]
    public async Task Housekeeping_removes_old_idempotency_keys_and_finished_refresh_tokens_and_keeps_the_rest()
    {
        var api = Api();
        var s = await Setup(api);
        var token = await SignIn(api, s.OwnerEmail);
        var old = await SignIn(api, s.OwnerEmail);
        var key = Guid.NewGuid().ToString("N");
        await Post(api, "/api/v1/payments/receipts", new ReceivePaymentRequest(s.Customer, s.Branch, s.Cash, "Cash", 5m, Day), token.AccessToken, key);
        await Post(api, "/api/v1/payments/receipts", new ReceivePaymentRequest(s.Customer, s.Branch, s.Cash, "Cash", 6m, Day), token.AccessToken, Guid.NewGuid().ToString("N"));
        await using (var db = fixture.Create(null).Db)
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE [ops].[IdempotencyRecord] SET [CreatedAtUtc] = DATEADD(DAY, -2, SYSUTCDATETIME()) WHERE [Key] = {0}", key);
            await db.Database.ExecuteSqlRawAsync("UPDATE [identity].[RefreshToken] SET [ExpiresAtUtc] = DATEADD(DAY, -40, SYSUTCDATETIME()) WHERE [UserId] = {0} AND [TokenHash] <> {1}", s.Owner, Hash(token.RefreshToken));
        }

        using var scope = _host.Scope(Guid.NewGuid());
        var keys = await scope.ServiceProvider.GetRequiredService<IdempotencyCleanupJob>().RunAsync();
        var tokens = await scope.ServiceProvider.GetRequiredService<RefreshTokenCleanupJob>().RunAsync();

        keys.ShouldBeGreaterThanOrEqualTo(1);
        tokens.ShouldBeGreaterThanOrEqualTo(1);
        (await Post(api, "/api/v1/auth/refresh", new RefreshRequest(token.RefreshToken))).StatusCode.ShouldBe(HttpStatusCode.OK); // the live one survived
        (await Post(api, "/api/v1/auth/refresh", new RefreshRequest(old.RefreshToken))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized); // gone
        await using var check = fixture.Create(null).Db;
        (await check.Set<IdempotencyRecord>().CountAsync(r => r.Key == key)).ShouldBe(0);
    }

    // ---- other tenants, rate limits, webhooks, OpenAPI ----------------------------------------------------------------

    [Fact]
    public async Task Another_business_cannot_see_the_invoice_through_the_api()
    {
        var api = Api();
        var a = await Setup(api);
        var b = await Setup(api);
        var invoice = await Draft(api, a, (await SignIn(api, a.OwnerEmail)).AccessToken);

        var theirs = await Get(api, $"/api/v1/sales-invoices/{invoice}", (await SignIn(api, b.OwnerEmail)).AccessToken);

        theirs.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---- penetration-style attempts across businesses (plan 12) -------------------------------------------------------

    [Fact]
    public async Task A_member_of_one_business_cannot_read_or_change_anything_of_another_through_any_route()
    {
        var api = Api();
        var a = await Setup(api);
        var b = await Setup(api);
        var tokenA = (await SignIn(api, a.OwnerEmail)).AccessToken;
        var tokenB = (await SignIn(api, b.OwnerEmail)).AccessToken;
        var issued = await IssuedInvoice(api, a, tokenA);
        var draft = await Draft(api, a, tokenA);
        var payment = (await Json(await Post(api, "/api/v1/payments/receipts", new ReceivePaymentRequest(a.Customer, a.Branch, a.Cash, "Cash", 5m, Day, Allocations: [new AllocationRequest(issued, 5m)]), tokenA, Guid.NewGuid().ToString("N"))))["id"]!.GetValue<Guid>();

        // by id: another business's records do not exist
        foreach (var url in new[] { $"/api/v1/sales-invoices/{issued}", $"/api/v1/products/{a.Product}", $"/api/v1/payments/{payment}" })
        {
            (await Get(api, url, tokenB)).StatusCode.ShouldBe(HttpStatusCode.NotFound, url);
        }

        // lists: only their own
        (await Json(await Get(api, "/api/v1/customers", tokenB))).ToJsonString().ShouldNotContain(a.Customer.ToString());
        (await Json(await Get(api, "/api/v1/sales-invoices", tokenB))).ToJsonString().ShouldNotContain(issued.ToString());
        (await Json(await Get(api, "/api/v1/payments", tokenB))).ToJsonString().ShouldNotContain(payment.ToString());

        // actions on their ids change nothing
        (await Post(api, $"/api/v1/sales-invoices/{draft}/issue", new { }, tokenB, Guid.NewGuid().ToString("N"))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Post(api, "/api/v1/payments/receipts", new ReceivePaymentRequest(b.Customer, b.Branch, b.Cash, "Cash", 5m, Day, Allocations: [new AllocationRequest(issued, 5m)]), tokenB, Guid.NewGuid().ToString("N")))
            .IsSuccessStatusCode.ShouldBeFalse();

        // building a document from their ids is refused whichever field carries them
        foreach (var request in new[]
        {
            new CreateSalesInvoiceRequest(b.Branch, a.Customer, [new SalesInvoiceLineRequest(b.Product, null, b.Unit, 1m, TaxId: b.Vat)], Day, WarehouseId: b.Warehouse),
            new CreateSalesInvoiceRequest(a.Branch, b.Customer, [new SalesInvoiceLineRequest(b.Product, null, b.Unit, 1m, TaxId: b.Vat)], Day, WarehouseId: b.Warehouse),
            new CreateSalesInvoiceRequest(b.Branch, b.Customer, [new SalesInvoiceLineRequest(a.Product, null, b.Unit, 1m, TaxId: b.Vat)], Day, WarehouseId: b.Warehouse),
            new CreateSalesInvoiceRequest(b.Branch, b.Customer, [new SalesInvoiceLineRequest(b.Product, null, b.Unit, 1m, TaxId: a.Vat)], Day, WarehouseId: b.Warehouse),
            new CreateSalesInvoiceRequest(b.Branch, b.Customer, [new SalesInvoiceLineRequest(b.Product, null, b.Unit, 1m, TaxId: b.Vat)], Day, WarehouseId: a.Warehouse),
        })
        {
            (await Post(api, "/api/v1/sales-invoices", request, tokenB)).IsSuccessStatusCode.ShouldBeFalse();
        }

        await using var db = fixture.Create(a.Activity).Db;
        (await db.Set<Bmp.Domain.Sales.SalesInvoice>().SingleAsync(i => i.Id == draft)).Status.ShouldBe(Bmp.Domain.Sales.SalesInvoiceStatus.Draft);
        await using var dbB = fixture.Create(b.Activity).Db;
        (await dbB.Set<Bmp.Domain.Sales.SalesInvoice>().CountAsync()).ShouldBe(0); // nothing was created on the other side
    }

    [Fact]
    public async Task The_business_comes_from_the_token_never_from_the_request()
    {
        var api = Api();
        var a = await Setup(api);
        var b = await Setup(api);
        var tokenB = (await SignIn(api, b.OwnerEmail)).AccessToken;

        foreach (var url in new[] { $"/api/v1/me?activityId={a.Activity}&businessId={a.Activity}&ActivityId={a.Activity}", "/api/v1/me" })
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
            request.Headers.Add("X-Activity-Id", a.Activity.ToString());
            request.Headers.Add("X-Business-Id", a.Activity.ToString());
            var response = await api.CreateClient().SendAsync(request);
            (await Json(response))["businessId"]!.GetValue<Guid>().ShouldBe(b.Activity);
        }

        // a body field named after the tenant is not part of any contract and changes nothing
        var body = $$"""{"activityId":"{{a.Activity}}","businessId":"{{a.Activity}}","branchId":"{{b.Branch}}","customerId":"{{b.Customer}}","warehouseId":"{{b.Warehouse}}","lines":[{"productId":"{{b.Product}}","unitId":"{{b.Unit}}","quantity":1,"taxId":"{{b.Vat}}"}]}""";
        var forged = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sales-invoices") { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        forged.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
        (await api.CreateClient().SendAsync(forged)).StatusCode.ShouldBe(HttpStatusCode.Created);
        await using var dbA = fixture.Create(a.Activity).Db;
        (await dbA.Set<Bmp.Domain.Sales.SalesInvoice>().CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task A_tampered_unsigned_or_foreign_token_opens_nothing()
    {
        var api = Api();
        var a = await Setup(api);
        var b = await Setup(api);
        var tokenA = (await SignIn(api, a.OwnerEmail)).AccessToken;
        var tokenB = (await SignIn(api, b.OwnerEmail)).AccessToken;

        static string B64(string json) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var parts = tokenB.Split('.');
        var payload = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(parts[1].Replace('-', '+').Replace('_', '/').PadRight((parts[1].Length + 3) / 4 * 4, '=')));
        var swapped = payload.Replace(b.Activity.ToString(), a.Activity.ToString(), StringComparison.OrdinalIgnoreCase);
        swapped.ShouldNotBe(payload); // the business id really is in the token

        var none = B64("""{"alg":"none","typ":"JWT"}""");
        var forgeries = new[]
        {
            $"{parts[0]}.{B64(swapped)}.{parts[2]}", // another business in the payload, the old signature
            $"{none}.{parts[1]}.", // alg none
            $"{none}.{B64(swapped)}.",
            tokenA[..^4] + (tokenA[^4..] == "AAAA" ? "BBBB" : "AAAA"), // damaged signature
            "not.a.token",
            string.Empty,
        };
        foreach (var token in forgeries)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
            if (token.Length > 0)
            {
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
            }

            (await api.CreateClient().SendAsync(request)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized, token);
        }

        // a token signed with a different key is refused by this host
        var elsewhere = Api(("Jwt:SigningKey", "another-signing-key-another-signing-key-2"));
        var s = await Setup(elsewhere);
        var foreign = (await SignIn(elsewhere, s.OwnerEmail)).AccessToken;
        (await Get(api, "/api/v1/me", foreign)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Live_answers_without_the_database_and_ready_says_unhealthy_while_migrations_are_pending()
    {
        var api = Api();
        await Setup(api); // a migrated, seeded database

        var live = await api.CreateClient().GetAsync("/health/live");
        var ready = await api.CreateClient().GetAsync("/health/ready");

        live.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await live.Content.ReadAsStringAsync()).ShouldBe("Healthy");
        ready.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, "this database was built from the model: it has no migration history, so every migration counts as pending");
        (await ready.Content.ReadAsStringAsync()).ShouldBe("Unhealthy");
    }

    [Fact]
    public async Task Every_response_is_marked_nosniff_unframed_and_uncached()
    {
        var api = Api();
        var response = await api.CreateClient().GetAsync("/health/live");

        response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        response.Headers.GetValues("Cache-Control").Single().ShouldContain("no-store");
        response.Headers.GetValues("Content-Security-Policy").Single().ShouldContain("frame-ancestors 'none'");
        response.Headers.GetValues("Referrer-Policy").ShouldBe(["no-referrer"]);
    }

    [Fact]
    public async Task Sign_in_is_rate_limited_per_address_with_a_retry_after()
    {
        var api = Api(("RateLimits:AuthPerMinute", "3"));
        var s = await Setup(api);

        var statuses = new List<HttpStatusCode>();
        HttpResponseMessage? last = null;
        for (var i = 0; i < 5; i++)
        {
            last = await Post(api, "/api/v1/auth/token", new SignInRequest(s.OwnerEmail, "Wrong-password-1"));
            statuses.Add(last.StatusCode);
        }

        statuses.Count(c => c == HttpStatusCode.TooManyRequests).ShouldBeGreaterThanOrEqualTo(2);
        last!.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        last.Headers.Contains("Retry-After").ShouldBeTrue();
        (await Json(last))["code"]!.GetValue<string>().ShouldBe("RATE-1");
    }

    [Fact]
    public async Task The_whole_api_is_limited_per_user()
    {
        var api = Api(("RateLimits:PerMinute", "5"));
        var s = await Setup(api);
        var token = (await SignIn(api, s.OwnerEmail)).AccessToken;

        var results = new List<HttpStatusCode>();
        for (var i = 0; i < 8; i++)
        {
            results.Add((await Get(api, "/api/v1/me", token)).StatusCode);
        }

        results.ShouldContain(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task The_webhook_route_answers_404_for_an_unknown_gateway_400_for_rubbish_and_413_for_a_huge_body()
    {
        var api = Api();
        await Setup(api);
        var client = api.CreateClient();

        (await client.PostAsync("/webhooks/nothing", new StringContent("{}"))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.PostAsync("/webhooks/thawani", new StringContent("{ not json"))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.PostAsync("/webhooks/thawani", new StringContent(new string('x', 70_000)))).StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        (await client.GetAsync("/webhooks/thawani")).StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
    }

    [Fact]
    public async Task The_openapi_document_lists_the_versioned_endpoints()
    {
        var api = Api();
        await Setup(api);

        var document = await Json(await api.CreateClient().GetAsync("/openapi/v1.json"));

        document["info"]!["title"]!.GetValue<string>().ShouldContain("API");
        var paths = document["paths"]!.AsObject().Select(p => p.Key).ToList();
        paths.ShouldContain("/api/v1/auth/token");
        paths.ShouldContain("/api/v1/sales-invoices/{id}/issue");
        paths.ShouldContain("/api/v1/payments/receipts");
        paths.Where(p => p.StartsWith("/api/", StringComparison.Ordinal)).ShouldAllBe(p => p.StartsWith("/api/v1/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_selling_loop_works_end_to_end_over_http()
    {
        var api = Api();
        var s = await Setup(api);
        var token = (await SignIn(api, s.OwnerEmail)).AccessToken;

        var invoice = await IssuedInvoice(api, s, token); // 31.500
        var receipt = await Post(api, "/api/v1/payments/receipts", new ReceivePaymentRequest(s.Customer, s.Branch, s.Cash, "Cash", 31.5m, Day, Allocations: [new AllocationRequest(invoice, 31.5m)]), token, Guid.NewGuid().ToString("N"));

        receipt.StatusCode.ShouldBe(HttpStatusCode.Created);
        receipt.Headers.Location!.ToString().ShouldStartWith("/api/v1/payments/");
        var sale = await Json(await Get(api, $"/api/v1/sales-invoices/{invoice}", token));
        (sale["status"]!.GetValue<string>(), sale["balance"]!.GetValue<decimal>()).ShouldBe(("Paid", 0m));
        var list = await Json(await Get(api, "/api/v1/payments?partyType=Customer", token));
        list["items"]!.AsArray().Count.ShouldBe(1);
        var tax = await Json(await Get(api, "/api/v1/reports/tax?from=2026-10-01&to=2026-10-31", token));
        tax["output"]!["tax"]!.GetValue<decimal>().ShouldBe(1.5m);
    }

    // ---------------------------------------------------------------------------------------------------------------

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private sealed record Scene(Guid Activity, Guid Owner, string OwnerEmail, Guid Branch, Guid Warehouse, Guid Customer, Guid Supplier, Guid Product, Guid Vat, Guid Unit, Guid Cash);

    private WebApplicationFactory<Program> Api(params (string Key, string Value)[] settings)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:DefaultConnection", fixture.ConnectionString);
            builder.UseSetting("Storage:AttachmentsRoot", HostHarness.StorageRoot);
            builder.UseSetting("Jwt:SigningKey", "test-signing-key-test-signing-key-123456");
            builder.UseSetting("RateLimits:PerMinute", "100000");
            builder.UseSetting("RateLimits:AuthPerMinute", "100000");
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }
        });
        _factories.Add(factory);
        return factory;
    }

    private async Task<Scene> Setup(WebApplicationFactory<Program> api, int extraCustomers = 0)
    {
        var (ownerId, email) = await NewUserWithPassword(api);
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(ownerId, new RegisterActivityCommand("Api Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var warehouse = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(ownerId, new ListWarehousesQuery(), activity)).Value.Single();
        var customer = (await _host.Run<CreateCustomerCommand, Result<Guid>>(
            ownerId, new CreateCustomerCommand(new PartyInput("CUS0", "Zed", null, null, null, null, null, null, null, null), CustomerType.Business, null), activity)).Value;
        for (var i = 1; i <= extraCustomers; i++)
        {
            await _host.Run<CreateCustomerCommand, Result<Guid>>(
                ownerId, new CreateCustomerCommand(new PartyInput($"CUS{i}", $"Customer {i}", null, null, null, null, null, null, null, null), CustomerType.Individual, null), activity);
        }

        var supplier = (await _host.Run<CreateSupplierCommand, Result<Guid>>(
            ownerId, new CreateSupplierCommand(new PartyInput("SUP1", "Acme", null, null, null, null, null, null, null, null), null), activity)).Value;
        var taxes = (await _host.Run<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>(ownerId, new ListTaxesQuery(), activity)).Value;
        var vat = taxes.Single(t => t.Code == "VAT-STD").Id;
        var unit = (await _host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(ownerId, new ListUnitsQuery(), activity)).Value.Single(u => u.Code == "PCS").Id;
        var product = (await _host.Run<CreateProductCommand, Result<Guid>>(
            ownerId, new CreateProductCommand(new ProductInput(null, "Item", null, ProductType.Goods, null, unit, null, true, null), null, 15m, null), activity)).Value;
        var cash = (await _host.Run<CreateFinancialAccountCommand, Result<Guid>>(
            ownerId, new CreateFinancialAccountCommand(FinancialAccountType.Cash, null, "CASH", "Cash", null, null, null, null, 0m), activity)).Value;
        var purchase = (await _host.Run<CreatePurchaseInvoiceCommand, Result<Guid>>(
            ownerId, new CreatePurchaseInvoiceCommand(
                warehouse.BranchId, supplier, "SI-1", Day, Day, null, warehouse.Id, null, null, [new PurchaseInvoiceLine(product, null, unit, 1000m, 10m, 0m, vat, null, null)]), activity)).Value;
        (await _host.Run<PostPurchaseInvoiceCommand, Result>(ownerId, new PostPurchaseInvoiceCommand(purchase), activity)).IsSuccess.ShouldBeTrue();
        return new Scene(activity, ownerId, email, warehouse.BranchId, warehouse.Id, customer, supplier, product, vat, unit, cash);
    }

    private async Task<(Guid Id, string Email)> NewUserWithPassword(WebApplicationFactory<Program> api)
    {
        var (id, email) = await fixture.NewUser(null);
        using var scope = api.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<AppUser>>();
        var user = await users.FindByIdAsync(id.ToString());
        (await users.AddPasswordAsync(user!, Password)).Succeeded.ShouldBeTrue();
        (await users.SetLockoutEnabledAsync(user!, true)).Succeeded.ShouldBeTrue(); // users made through the manager have it on (AllowedForNewUsers); the test fixture bypasses the manager
        return (id, email);
    }

    private async Task<string> AddMember(WebApplicationFactory<Program> api, Guid activity, string systemRole)
    {
        var (id, email) = await NewUserWithPassword(api);
        await using var db = fixture.Create(activity).Db;
        var role = await db.Set<Role>().SingleAsync(r => r.SystemRoleKey == systemRole);
        var membership = ActivityMembership.Member(id, BranchScope.All);
        db.Add(membership);
        membership.AssignRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
        await db.SaveChangesAsync();
        return email;
    }

    private static async Task<TokenResponse> SignIn(WebApplicationFactory<Program> api, string email)
    {
        var response = await Post(api, "/api/v1/auth/token", new SignInRequest(email, Password));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<TokenResponse>(Options))!;
    }

    private async Task<Guid> Draft(WebApplicationFactory<Program> api, Scene s, string token)
    {
        var response = await Post(api, "/api/v1/sales-invoices", new CreateSalesInvoiceRequest(s.Branch, s.Customer, [new SalesInvoiceLineRequest(s.Product, null, s.Unit, 2m, TaxId: s.Vat)], Day, WarehouseId: s.Warehouse), token);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await Json(response))["id"]!.GetValue<Guid>();
    }

    private async Task<Guid> IssuedInvoice(WebApplicationFactory<Program> api, Scene s, string token)
    {
        var id = await Draft(api, s, token);
        (await Post(api, $"/api/v1/sales-invoices/{id}/issue", new { }, token, Guid.NewGuid().ToString("N"))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        return id;
    }

    private static Task<HttpResponseMessage> Get(WebApplicationFactory<Program> api, string url, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return api.CreateClient().SendAsync(request);
    }

    private static Task<HttpResponseMessage> Post<T>(WebApplicationFactory<Program> api, string url, T body, string? token = null, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body, options: Options) };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return api.CreateClient().SendAsync(request);
    }

    private static Task<HttpResponseMessage> Send(WebApplicationFactory<Program> api, HttpMethod method, string url, object? body, string token, string? key = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: Options);
        }

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return api.CreateClient().SendAsync(request);
    }

    private static string Hash(string token) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));

    private static async Task<JsonNode> Json(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
}
