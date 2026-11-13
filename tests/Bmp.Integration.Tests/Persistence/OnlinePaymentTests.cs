using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Bmp.Application.Abstractions;
using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Finance;
using Bmp.Application.Modules;
using Bmp.Application.Sales;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Platform;
using Bmp.Domain.Sales;
using Bmp.Infrastructure.Payments;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>Phase 8, gate G5: OPY-1..8 and R22..R26. The Thawani adapter runs for real; only its HTTP calls are scripted.</summary>
public sealed class OnlinePaymentTests : IClassFixture<DbFixture>, IDisposable
{
    private const string SecretKey = "sk_test_SUPER_SECRET_KEY_9f3a";
    private const string WebhookSecret = "whsec_TOP_SECRET_WEBHOOK_77b1";
    private const string PublishableKey = "pk_test_PUBLISHABLE_abc";
    private static readonly DateOnly Today = new(2026, 10, 7);

    private readonly DbFixture _fixture;
    private readonly ScriptedHandler _provider = new();
    private readonly LogCapture _logs = new();
    private readonly HostHarness _host;
    private readonly DateTime _start = DateTime.UtcNow;

    public OnlinePaymentTests(DbFixture fixture)
    {
        _fixture = fixture;
        _host = new HostHarness(
            fixture.ConnectionString,
            services =>
            {
                services.AddHttpClient(ThawaniProvider.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => _provider);
                services.AddSingleton<ILoggerProvider>(_logs);
            });
    }

    public void Dispose() => _host.Dispose();

    private HostHarness Host => _host;

    private sealed record Scene(Guid Activity, Guid Owner, Guid Cashier, Guid Branch, Guid Warehouse, Guid Customer, Guid Product, Guid Vat, Guid Bank);

    [Fact]
    public async Task Gateway_secrets_are_write_only_encrypted_and_never_shown_or_audited()
    {
        var s = await Setup(configureGateway: false);

        (await Save(s, s.Bank, SecretKey, WebhookSecret)).IsSuccess.ShouldBeTrue();

        var view = (await Host.Run<GetGatewaySettingsQuery, Result<GatewaySettingsView>>(s.Owner, new GetGatewaySettingsQuery("THAWANI"), s.Activity)).Value;
        (view.Configured, view.HasSecretKey, view.HasWebhookSecret, view.Active, view.PublishableKey).ShouldBe((true, true, true, true, PublishableKey));
        typeof(GatewaySettingsView).GetProperties().Select(p => p.Name).ShouldNotContain(n => n.Contains("Secret", StringComparison.OrdinalIgnoreCase) && n != "HasSecretKey" && n != "HasWebhookSecret");

        await using var db = _fixture.Create(s.Activity).Db;
        var row = await db.Set<ActivityPaymentGateway>().AsNoTracking().SingleAsync();
        row.SecretKeyProtected.ShouldNotContain(SecretKey);
        row.WebhookSecretProtected.ShouldNotContain(WebhookSecret);
        row.SecretKeyProtected.ShouldNotBeNullOrWhiteSpace();

        // R25: not one audit value holds a secret, even the automatic old/new snapshot of the entity.
        var audit = await db.Set<Bmp.Domain.Audit.AuditLog>().AsNoTracking().Where(a => a.ActivityId == s.Activity).ToListAsync();
        string.Join('\n', audit.Select(a => a.OldValues + a.NewValues + a.Reason)).ShouldNotContain(SecretKey);
        string.Join('\n', audit.Select(a => a.OldValues + a.NewValues + a.Reason)).ShouldNotContain(WebhookSecret);

        // A blank secret on a later save keeps the stored one (so the owner never reads one back to edit the rest).
        (await Save(s, s.Bank, null, null, mode: GatewayMode.Live)).IsSuccess.ShouldBeTrue();
        (await Host.Run<GetGatewaySettingsQuery, Result<GatewaySettingsView>>(s.Owner, new GetGatewaySettingsQuery("THAWANI"), s.Activity)).Value
            .ShouldSatisfyAllConditions(v => v.Mode.ShouldBe(GatewayMode.Live), v => v.HasSecretKey.ShouldBeTrue());
    }

    [Fact]
    public async Task Only_the_owner_with_the_module_can_manage_the_gateway_and_an_active_gateway_needs_secrets()
    {
        var s = await Setup(configureGateway: false);

        (await Host.Run<SaveGatewaySettingsCommand, Result>(s.Cashier, new SaveGatewaySettingsCommand("THAWANI", GatewayMode.Test, PublishableKey, SecretKey, WebhookSecret, s.Bank, true), s.Activity))
            .Error!.Code.ShouldBe("ROL-6");
        (await Save(s, s.Bank, null, null)).Error!.Type.ShouldBe(ErrorType.Validation); // active, but no secrets yet (OPY-1)
        (await Save(s, Guid.NewGuid(), SecretKey, WebhookSecret)).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await Host.Run<SaveGatewaySettingsCommand, Result>(s.Owner, new SaveGatewaySettingsCommand("NOPE", GatewayMode.Test, null, SecretKey, WebhookSecret, s.Bank, true), s.Activity))
            .Error!.Type.ShouldBe(ErrorType.NotFound);

        var trial = await NewActivityWithoutModule();
        (await Host.Run<SaveGatewaySettingsCommand, Result>(trial.Owner, new SaveGatewaySettingsCommand("THAWANI", GatewayMode.Test, null, SecretKey, WebhookSecret, Guid.NewGuid(), true), trial.Activity))
            .Error!.Code.ShouldNotBeNullOrEmpty(); // the module gate refuses before anything else
    }

    [Fact]
    public async Task Initiating_creates_a_pending_transaction_and_sends_the_provider_the_amount_in_baisa()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m); // 31.500

        var started = (await Initiate(s, invoice)).Value;

        started.RedirectUrl.ToString().ShouldBe("https://uatcheckout.thawani.om/pay/sess_1?key=" + PublishableKey);
        var call = _provider.Requests.Single();
        call.Method.ShouldBe(HttpMethod.Post);
        call.Headers["thawani-api-key"].ShouldBe(SecretKey);
        var body = JsonNode.Parse(call.Body)!;
        (body["client_reference_id"]!.GetValue<string>(), body["products"]![0]!["unit_amount"]!.GetValue<long>()).ShouldBe((started.Reference, 31500L));

        var transaction = (await Status(s, started.Reference)).Value;
        (transaction.Status, transaction.Amount, transaction.CurrencyCode).ShouldBe((OnlinePaymentStatus.Pending, 31.5m, "OMR"));
        // R23: the customer coming back, however many times, changes nothing.
        await Status(s, started.Reference);
        (await Status(s, started.Reference)).Value.Status.ShouldBe(OnlinePaymentStatus.Pending);
        (await Invoice(s, invoice)).Value.PaidAmount.ShouldBe(0m);
    }

    [Fact]
    public async Task Initiating_needs_an_open_invoice_an_active_gateway_and_survives_a_provider_timeout_cleanly()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m);
        var draft = (await Host.Run<CreateSalesInvoiceCommand, Result<Guid>>(
            s.Owner, new CreateSalesInvoiceCommand(s.Branch, s.Customer, Today, null, s.Warehouse, null, [new SalesInvoiceLine(s.Product, null, await Pcs(s), 1m, null, 0m, s.Vat, null)]), s.Activity)).Value;

        (await Initiate(s, draft)).Error!.Code.ShouldBe("OPY-2");
        (await Initiate(s, Guid.NewGuid())).Error!.Type.ShouldBe(ErrorType.NotFound);
        _provider.Fail = true;
        (await Initiate(s, invoice)).Error!.Code.ShouldBe("OPY-2"); // provider down: nothing was saved
        await using var db = _fixture.Create(s.Activity).Db;
        (await db.Set<OnlinePaymentTransaction>().CountAsync()).ShouldBe(0);

        _provider.Fail = false;
        (await Host.Run<SaveGatewaySettingsCommand, Result>(s.Owner, new SaveGatewaySettingsCommand("THAWANI", GatewayMode.Test, PublishableKey, null, null, s.Bank, false), s.Activity)).IsSuccess.ShouldBeTrue();
        (await Initiate(s, invoice)).Error!.Code.ShouldBe("OPY-1"); // switched off
    }

    [Fact]
    public async Task B_35_the_customer_is_only_sent_back_to_a_host_the_business_named_over_https()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 1m);
        _provider.Answer("checkout/session", """{"success":true,"code":2004,"data":{"session_id":"sess_b35"}}""", HttpMethod.Post);

        async Task<Result<InitiatedOnlinePayment>> Try(string success, string cancel) =>
            await Host.Run<InitiateOnlinePaymentCommand, Result<InitiatedOnlinePayment>>(s.Owner, new InitiateOnlinePaymentCommand(invoice, "THAWANI", new Uri(success), new Uri(cancel)), s.Activity);

        (await Try("https://evil.example/pay", "https://shop.example/pay/cancel")).Error!.Code.ShouldBe("OPY-2"); // either address on a stranger's host
        (await Try("https://shop.example/pay", "https://evil.example/cancel")).Error!.Code.ShouldBe("OPY-2");
        (await Try("http://shop.example/pay", "http://shop.example/cancel")).Error!.Code.ShouldBe("OPY-2"); // plain http is refused
        (await Try("https://shop.example.evil.example/pay", "https://shop.example/cancel")).Error!.Code.ShouldBe("OPY-2"); // a longer host is a different host
        await using (var db = _fixture.Create(s.Activity).Db)
        {
            (await db.Set<OnlinePaymentTransaction>().CountAsync()).ShouldBe(0); // nothing was started
        }

        (await Try("https://SHOP.example/pay/return", "https://shop.example/pay/cancel")).IsSuccess.ShouldBeTrue(); // the host's case does not matter

        // No hosts at all: nobody can pay online until the business names one.
        (await Host.Run<SaveGatewaySettingsCommand, Result>(s.Owner, new SaveGatewaySettingsCommand("THAWANI", GatewayMode.Test, PublishableKey, null, null, s.Bank, true, string.Empty), s.Activity)).IsSuccess.ShouldBeTrue();
        (await Initiate(s, invoice)).Error!.Code.ShouldBe("OPY-2");
        (await Host.Run<SaveGatewaySettingsCommand, Result>(s.Owner, new SaveGatewaySettingsCommand("THAWANI", GatewayMode.Test, PublishableKey, null, null, s.Bank, true, "https://shop.example/"), s.Activity))
            .Error!.Type.ShouldBe(ErrorType.Validation); // host names only, not addresses
    }

    [Fact]
    public async Task A_valid_paid_webhook_creates_the_payment_allocates_it_and_moves_the_account_once()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m);
        var started = (await Initiate(s, invoice)).Value;

        var result = await Deliver(Paid(started.Reference));

        result.Outcome.ShouldBe(WebhookOutcome.Processed, result.Detail);
        var transaction = (await Status(s, started.Reference)).Value;
        (transaction.Status, transaction.PaymentId is not null).ShouldBe((OnlinePaymentStatus.Succeeded, true));
        var sale = (await Invoice(s, invoice)).Value;
        (sale.PaidAmount, sale.Balance, sale.Status).ShouldBe((31.5m, 0m, SalesInvoiceStatus.Paid));
        var payment = (await Host.Run<GetPaymentQuery, Result<PaymentView>>(s.Owner, new GetPaymentQuery(transaction.PaymentId!.Value), s.Activity)).Value;
        (payment.MethodKind, payment.Status, payment.Amount, payment.AllocatedAmount, payment.Reference).ShouldBe((PaymentMethodKind.Online, PaymentStatus.Successful, 31.5m, 31.5m, "pay_" + started.Reference));
        (await Account(s)).CurrentBalance.ShouldBe(31.5m);
        (await EventsAsync()).Select(e => e.ProcessingStatus).ShouldBe([WebhookProcessingStatus.Processed]);
    }

    [Fact]
    public async Task A_duplicate_delivery_is_acknowledged_and_ignored_even_when_two_arrive_at_once()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m);
        var started = (await Initiate(s, invoice)).Value;
        var body = Paid(started.Reference);

        (await Deliver(body)).Outcome.ShouldBe(WebhookOutcome.Processed);
        (await Deliver(body)).Outcome.ShouldBe(WebhookOutcome.Duplicate);

        var again = await Initiate(s, await IssuedInvoice(s, 2m));
        var raced = await Task.WhenAll(Deliver(Paid(again.Value.Reference)), Deliver(Paid(again.Value.Reference)));
        raced.Select(r => r.Outcome).Order().ShouldBe([WebhookOutcome.Processed, WebhookOutcome.Duplicate]);

        await using var db = _fixture.Create(s.Activity).Db;
        (await db.Set<Payment>().CountAsync(p => p.MethodKind == PaymentMethodKind.Online)).ShouldBe(2); // one per invoice, never two
        (await Account(s)).CurrentBalance.ShouldBe(63m);
    }

    [Fact]
    public async Task Two_different_events_for_one_payment_still_make_one_payment()
    {
        var s = await Setup();
        var started = (await Initiate(s, await IssuedInvoice(s, 2m))).Value;

        var results = await Task.WhenAll(Deliver(Paid(started.Reference, eventId: "evt_a")), Deliver(Paid(started.Reference, eventId: "evt_b")));

        results.ShouldAllBe(r => r.Outcome == WebhookOutcome.Processed);
        await using var db = _fixture.Create(s.Activity).Db;
        (await db.Set<Payment>().CountAsync(p => p.MethodKind == PaymentMethodKind.Online)).ShouldBe(1);
        (await Account(s)).CurrentBalance.ShouldBe(31.5m);
    }

    [Fact]
    public async Task A_forged_a_replayed_and_an_unsigned_webhook_change_nothing()
    {
        var s = await Setup();
        var started = (await Initiate(s, await IssuedInvoice(s, 2m))).Value;
        var body = Paid(started.Reference);

        (await Deliver(body, secret: "not-the-secret")).Outcome.ShouldBe(WebhookOutcome.Rejected); // forged
        (await Deliver(body.Replace("31500", "31501"), signedBody: body)).Outcome.ShouldBe(WebhookOutcome.Rejected); // tampered after signing
        (await Deliver(body, age: TimeSpan.FromMinutes(30))).Outcome.ShouldBe(WebhookOutcome.Rejected); // replayed long after
        (await Deliver(body, sign: false)).Outcome.ShouldBe(WebhookOutcome.Rejected); // no signature at all

        (await Status(s, started.Reference)).Value.Status.ShouldBe(OnlinePaymentStatus.Pending);
        (await Account(s)).CurrentBalance.ShouldBe(0m);
        (await EventsAsync()).ShouldAllBe(e => e.ProcessingStatus == WebhookProcessingStatus.Rejected && !e.SignatureValid, string.Join(",", (await EventsAsync()).Select(e => $"{e.ProcessingStatus}/{e.SignatureValid}/{e.ProcessingError}")));

        // R24: the forged copies did not take the genuine event's id, so the real delivery still goes through.
        (await Deliver(body)).Outcome.ShouldBe(WebhookOutcome.Processed);
        (await Account(s)).CurrentBalance.ShouldBe(31.5m);
    }

    [Fact]
    public async Task A_signed_webhook_whose_amount_currency_or_reference_does_not_match_is_rejected()
    {
        var s = await Setup();
        var started = (await Initiate(s, await IssuedInvoice(s, 2m))).Value;

        (await Deliver(Paid(started.Reference, amountBaisa: 1000))).Outcome.ShouldBe(WebhookOutcome.Rejected); // less than asked
        (await Deliver(Paid(started.Reference, currency: "USD", eventId: "evt_c"))).Outcome.ShouldBe(WebhookOutcome.Rejected);

        var events = await EventsAsync();
        events.Count(e => e.ProcessingStatus == WebhookProcessingStatus.Rejected && e.SignatureValid).ShouldBe(2); // signed, but failed a check: kept as rejected, under an id of its own

        events.Where(e => e.ProcessingStatus == WebhookProcessingStatus.Rejected).ShouldAllBe(e => e.ProcessingError != null);
    }

    [Fact]
    public async Task A_success_event_that_carries_no_amount_is_confirmed_with_the_provider_and_recorded_from_its_answer()
    {
        var s = await Setup();
        var started = (await Initiate(s, await IssuedInvoice(s, 2m))).Value;
        var bare = new JsonObject
        {
            ["event_type"] = "payment.succeeded",
            ["data"] = new JsonObject { ["session_id"] = "sess_" + started.Reference, ["client_reference_id"] = started.Reference },
        }.ToJsonString();

        (await Deliver(bare)).Outcome.ShouldBe(WebhookOutcome.Processed);

        (await Status(s, started.Reference)).Value.Status.ShouldBe(OnlinePaymentStatus.Succeeded);
        (await Account(s)).CurrentBalance.ShouldBe(31.5m); // the amount came from the provider, not from the message
    }

    [Fact]
    public async Task A_signed_success_the_provider_does_not_confirm_is_held_for_review_and_changes_nothing()
    {
        var s = await Setup();
        var started = (await Initiate(s, await IssuedInvoice(s, 2m))).Value;
        var unpaid = $$$"""{"success":true,"data":{"payment_status":"unpaid","total_amount":"31500","client_reference_id":"{{{started.Reference}}}"}}""";

        (await Deliver(Paid(started.Reference), providerSays: unpaid)).Outcome.ShouldBe(WebhookOutcome.ManualReview);

        (await Status(s, started.Reference)).Value.Status.ShouldBe(OnlinePaymentStatus.Pending);
        (await Account(s)).CurrentBalance.ShouldBe(0m);
        (await EventsAsync()).Single().ProcessingStatus.ShouldBe(WebhookProcessingStatus.ManualReview);
    }

    [Fact]
    public async Task A_provider_that_cannot_be_reached_for_the_confirmation_holds_the_event_instead_of_failing_it()
    {
        var s = await Setup();
        var started = (await Initiate(s, await IssuedInvoice(s, 2m))).Value;
        _provider.Fail = true;

        var result = await Deliver(Paid(started.Reference), providerSays: "{}");

        result.Outcome.ShouldBe(WebhookOutcome.ManualReview);
        _provider.Fail = false;
        (await Status(s, started.Reference)).Value.Status.ShouldBe(OnlinePaymentStatus.Pending);
    }

    [Fact]
    public async Task An_unknown_reference_and_an_unsupported_gateway_are_not_trusted()
    {
        await Setup();

        (await Deliver(Paid("BMP-does-not-exist"))).Outcome.ShouldBe(WebhookOutcome.Rejected);
        (await Deliver("{ not json", sign: false)).Outcome.ShouldBe(WebhookOutcome.Rejected);
        (await Deliver(Paid("BMP-x"), gateway: "UNKNOWN")).Outcome.ShouldBe(WebhookOutcome.UnknownGateway);
        (await EventsAsync()).ShouldAllBe(e => e.ProcessingStatus == WebhookProcessingStatus.Rejected && e.ActivityId == null, string.Join(",", (await EventsAsync()).Select(e => $"{e.ProcessingStatus}/{e.ActivityId}/{e.ProcessingError}")));
    }

    [Fact]
    public async Task A_webhook_signed_with_another_Activitys_secret_is_rejected()
    {
        var a = await Setup();
        var b = await Setup(webhookSecret: "whsec_OTHER_ACTIVITY_SECRET");
        var started = (await Initiate(a, await IssuedInvoice(a, 2m))).Value;

        (await Deliver(Paid(started.Reference), secret: "whsec_OTHER_ACTIVITY_SECRET")).Outcome.ShouldBe(WebhookOutcome.Rejected);
        (await Deliver(Paid(started.Reference))).Outcome.ShouldBe(WebhookOutcome.Processed);
        (await Account(b)).CurrentBalance.ShouldBe(0m);
    }

    [Fact]
    public async Task Events_arriving_out_of_order_never_undo_or_double_a_settled_payment()
    {
        var s = await Setup();
        var started = (await Initiate(s, await IssuedInvoice(s, 2m))).Value;

        (await Deliver(Paid(started.Reference))).Outcome.ShouldBe(WebhookOutcome.Processed);
        (await Deliver(Unpaid(started.Reference, "cancelled"))).Outcome.ShouldBe(WebhookOutcome.Processed); // late "cancelled": nothing to do
        (await Status(s, started.Reference)).Value.Status.ShouldBe(OnlinePaymentStatus.Succeeded);
        (await Account(s)).CurrentBalance.ShouldBe(31.5m);

        // A failed attempt first, then the success inside the same provider session: the success is real money.
        var second = (await Initiate(s, await IssuedInvoice(s, 2m))).Value;
        (await Deliver(Unpaid(second.Reference, "failed"))).Outcome.ShouldBe(WebhookOutcome.Processed);
        (await Status(s, second.Reference)).Value.Status.ShouldBe(OnlinePaymentStatus.Failed);
        (await Deliver(Paid(second.Reference))).Outcome.ShouldBe(WebhookOutcome.Processed);
        (await Status(s, second.Reference)).Value.Status.ShouldBe(OnlinePaymentStatus.Succeeded);
        (await Account(s)).CurrentBalance.ShouldBe(63m);
    }

    [Fact]
    public async Task A_failed_or_cancelled_event_creates_no_payment_and_leaves_the_invoice_open()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m);
        var started = (await Initiate(s, invoice)).Value;

        (await Deliver(Unpaid(started.Reference, "cancelled"))).Outcome.ShouldBe(WebhookOutcome.Processed);

        (await Status(s, started.Reference)).Value.Status.ShouldBe(OnlinePaymentStatus.Cancelled);
        (await Invoice(s, invoice)).Value.Balance.ShouldBe(31.5m);
        await using var db = _fixture.Create(s.Activity).Db;
        (await db.Set<Payment>().CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task A_webhook_for_a_suspended_Activity_is_stored_and_applied_when_it_is_active_again()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m);
        var started = (await Initiate(s, invoice)).Value;
        await ChangeActivity(s, a => a.Suspend("Unpaid"));

        var result = await Deliver(Paid(started.Reference));

        result.Outcome.ShouldBe(WebhookOutcome.Deferred);
        (await EventsAsync()).Single().ProcessingStatus.ShouldBe(WebhookProcessingStatus.Deferred);
        (await Status(s, started.Reference)).Value.Status.ShouldBe(OnlinePaymentStatus.Pending); // stored, not applied

        await ChangeActivity(s, a => a.Reactivate());
        using (var scope = WebhookScope())
        {
            (await scope.ServiceProvider.GetRequiredService<PaymentWebhookProcessor>().ReprocessDeferredAsync()).ShouldBe(1);
        }

        (await Status(s, started.Reference)).Value.Status.ShouldBe(OnlinePaymentStatus.Succeeded);
        (await Account(s)).CurrentBalance.ShouldBe(31.5m);
        (await EventsAsync()).Single().ProcessingStatus.ShouldBe(WebhookProcessingStatus.Processed);
    }

    [Fact]
    public async Task A_pending_transaction_past_its_window_is_paid_or_expired_by_the_job_and_a_second_run_changes_nothing()
    {
        var s = await Setup();
        var stale = (await Initiate(s, await IssuedInvoice(s, 2m))).Value;
        var late = (await Initiate(s, await IssuedInvoice(s, 2m))).Value;
        await Age(s, stale.TransactionId, late.TransactionId);
        _provider.Answer("sess_1", """{"success":true,"data":{"payment_status":"unpaid","total_amount":31500,"client_reference_id":"X"}}""");
        _provider.Answer("sess_2", $$$"""{"success":true,"data":{"payment_status":"paid","total_amount":31500,"client_reference_id":"{{{late.Reference}}}","invoice":"inv_9"}}""");
        _provider.Answer("payments", """{"data":[{"payment_id":"pay_late"}]}""");

        OnlinePaymentExpiryResult first;
        using (var scope = WebhookScope())
        {
            first = await scope.ServiceProvider.GetRequiredService<OnlinePaymentExpiryJob>().RunAsync();
        }

        (first.Examined, first.Paid, first.Expired).ShouldBe((2, 1, 1));
        (await Status(s, stale.Reference)).Value.Status.ShouldBe(OnlinePaymentStatus.Expired);
        (await Status(s, late.Reference)).Value.Status.ShouldBe(OnlinePaymentStatus.Succeeded);
        (await Account(s)).CurrentBalance.ShouldBe(31.5m);

        using (var scope = WebhookScope())
        {
            (await scope.ServiceProvider.GetRequiredService<OnlinePaymentExpiryJob>().RunAsync()).Examined.ShouldBe(0);
        }
    }

    [Fact]
    public async Task Refreshing_asks_the_provider_and_applies_the_answer_without_a_webhook()
    {
        var s = await Setup();
        var started = (await Initiate(s, await IssuedInvoice(s, 2m))).Value;
        _provider.Answer("sess_1", $$$"""{"data":{"payment_status":"paid","total_amount":31500,"client_reference_id":"{{{started.Reference}}}","invoice":"inv_1"}}""");
        _provider.Answer("payments", """{"data":[{"payment_id":"pay_q"}]}""");

        var view = (await Host.Run<RefreshOnlinePaymentCommand, Result<OnlinePaymentView>>(s.Owner, new RefreshOnlinePaymentCommand(started.TransactionId), s.Activity)).Value;

        view.Status.ShouldBe(OnlinePaymentStatus.Succeeded);
        (await Account(s)).CurrentBalance.ShouldBe(31.5m);
    }

    [Fact]
    public async Task An_online_refund_makes_the_local_refund_only_after_the_provider_confirms()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m);
        var started = (await Initiate(s, invoice)).Value;
        await Deliver(Paid(started.Reference));
        var transactionId = started.TransactionId;

        _provider.Answer("refunds", """{"success":true,"data":{"refund_id":"rf_1","status":"failed"}}""");
        var failed = (await Host.Run<RefundOnlinePaymentCommand, Result<OnlineRefundOutcome>>(s.Owner, new RefundOnlinePaymentCommand(transactionId, 10m, "Customer asked"), s.Activity)).Value;
        (failed.Status, failed.RefundPaymentId).ShouldBe((OnlineRefundStatus.Failed, null));
        (await Account(s)).CurrentBalance.ShouldBe(31.5m); // nothing moved locally

        _provider.Answer("refunds", """{"success":true,"data":{"refund_id":"rf_2","status":"pending"}}""");
        (await Host.Run<RefundOnlinePaymentCommand, Result<OnlineRefundOutcome>>(s.Owner, new RefundOnlinePaymentCommand(transactionId, 10m, "Customer asked"), s.Activity)).Value.Status.ShouldBe(OnlineRefundStatus.Requested);
        (await Account(s)).CurrentBalance.ShouldBe(31.5m);

        _provider.Answer("refunds", """{"success":true,"data":{"refund_id":"rf_3","status":"succeeded"}}""");
        var done = (await Host.Run<RefundOnlinePaymentCommand, Result<OnlineRefundOutcome>>(s.Owner, new RefundOnlinePaymentCommand(transactionId, 31.5m, "Whole order returned"), s.Activity)).Value;
        done.Status.ShouldBe(OnlineRefundStatus.Succeeded);
        (await Account(s)).CurrentBalance.ShouldBe(0m);
        (await Status(s, started.Reference)).Value.Status.ShouldBe(OnlinePaymentStatus.Refunded);
        (await Invoice(s, invoice)).Value.Balance.ShouldBe(31.5m); // the invoice owes again
        (await Host.Run<RefundOnlinePaymentCommand, Result<OnlineRefundOutcome>>(s.Owner, new RefundOnlinePaymentCommand(transactionId, 1m, "More"), s.Activity)).Error!.Code.ShouldBe("OPY-8");
        (await Host.Run<RefundOnlinePaymentCommand, Result<OnlineRefundOutcome>>(s.Cashier, new RefundOnlinePaymentCommand(transactionId, 1m, "x"), s.Activity)).Error!.Code.ShouldBe("ROL-6");
    }

    [Fact]
    public async Task No_secret_reaches_a_stored_payload_an_audit_value_or_a_log_line()
    {
        var s = await Setup();
        var started = (await Initiate(s, await IssuedInvoice(s, 2m))).Value;
        var body = Paid(started.Reference).Replace("\"currency\"", "\"api_key\":\"" + SecretKey + "\",\"signature_hint\":\"" + WebhookSecret + "\",\"currency\"");

        (await Deliver(body)).Outcome.ShouldBe(WebhookOutcome.Processed);
        (await Deliver(body, secret: "forged")).Outcome.ShouldBe(WebhookOutcome.Rejected); // a forged copy is rejected, it is not a duplicate
        (await Deliver(body.Replace("evt", "x") + " ", secret: "forged")).Outcome.ShouldBe(WebhookOutcome.Rejected);

        var stored = string.Join('\n', (await EventsAsync()).Select(e => e.PayloadJson));
        stored.ShouldNotContain(SecretKey);
        stored.ShouldNotContain(WebhookSecret);
        stored.ShouldContain("***");

        await using var db = _fixture.Create(s.Activity).Db;
        var audit = string.Join('\n', (await db.Set<Bmp.Domain.Audit.AuditLog>().AsNoTracking().ToListAsync()).Select(a => a.OldValues + a.NewValues + a.Reason));
        audit.ShouldNotContain(SecretKey);
        audit.ShouldNotContain(WebhookSecret);

        // R25, gate G5: every log line written while the whole suite above ran is searched for the secrets.
        _logs.Text.ShouldNotContain(SecretKey);
        _logs.Text.ShouldNotContain(WebhookSecret);
        _logs.Text.ShouldNotContain("SUPER_SECRET");
        _logs.Count.ShouldBeGreaterThan(0);
    }

    // ---------------------------------------------------------------------------------------------------------------

    private async Task<Scene> Setup(bool configureGateway = true, string webhookSecret = WebhookSecret)
    {
        var owner = await _fixture.NewUser();
        var activity = (await Host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Pay Online", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await Host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        (await Host.Run<EnableModuleCommand, Result>(Guid.NewGuid(), new EnableModuleCommand(activity, ModuleCodes.OnlinePayments, "Test", true), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var warehouse = (await Host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single();
        var customer = (await Host.Run<CreateCustomerCommand, Result<Guid>>(
            owner, new CreateCustomerCommand(new PartyInput("CUS1", "Zed", null, null, null, null, null, null, null, null), CustomerType.Business, null), activity)).Value;
        var taxes = (await Host.Run<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>(owner, new ListTaxesQuery(), activity)).Value;
        var bank = (await Host.Run<CreateFinancialAccountCommand, Result<Guid>>(
            owner, new CreateFinancialAccountCommand(FinancialAccountType.Bank, null, "BANK", "Bank", null, "Bank Muscat", "123", null, 0m), activity)).Value;
        var scene = new Scene(activity, owner, await AddMember(activity, SystemRoles.Cashier), warehouse.BranchId, warehouse.Id, customer, Guid.Empty, taxes.Single(t => t.Code == "VAT-STD").Id, bank);
        var pcs = await Pcs(scene);
        var product = (await Host.Run<CreateProductCommand, Result<Guid>>(
            owner, new CreateProductCommand(new ProductInput(null, "Item", null, ProductType.Goods, null, pcs, null, true, null), null, 15m, null), activity)).Value;
        scene = scene with { Product = product };

        // 100 pieces in stock so invoices can be issued.
        var supplier = (await Host.Run<CreateSupplierCommand, Result<Guid>>(
            owner, new CreateSupplierCommand(new PartyInput("SUP1", "Acme", null, null, null, null, null, null, null, null), null), activity)).Value;
        var purchase = (await Host.Run<Bmp.Application.Purchasing.CreatePurchaseInvoiceCommand, Result<Guid>>(
            owner, new Bmp.Application.Purchasing.CreatePurchaseInvoiceCommand(
                scene.Branch, supplier, "SI-1", Today, Today, null, scene.Warehouse, null, null,
                [new Bmp.Application.Purchasing.PurchaseInvoiceLine(product, null, pcs, 1000m, 10m, 0m, scene.Vat, null, null)]), activity)).Value;
        (await Host.Run<Bmp.Application.Purchasing.PostPurchaseInvoiceCommand, Result>(owner, new Bmp.Application.Purchasing.PostPurchaseInvoiceCommand(purchase), activity)).IsSuccess.ShouldBeTrue();

        if (configureGateway)
        {
            (await Save(scene, bank, SecretKey, webhookSecret)).IsSuccess.ShouldBeTrue();
            _webhookSecrets[activity] = webhookSecret;
        }

        return scene;
    }

    private readonly Dictionary<Guid, string> _webhookSecrets = [];

    private async Task<(Guid Activity, Guid Owner)> NewActivityWithoutModule()
    {
        var owner = await _fixture.NewUser();
        var activity = (await Host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("No Online", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await Host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        return (activity, owner);
    }

    private Task<Result> Save(Scene s, Guid account, string? secret, string? webhook, GatewayMode mode = GatewayMode.Test) =>
        Host.Run<SaveGatewaySettingsCommand, Result>(s.Owner, new SaveGatewaySettingsCommand("THAWANI", mode, PublishableKey, secret, webhook, account, true, "shop.example"), s.Activity);

    private async Task<Guid> IssuedInvoice(Scene s, decimal quantity)
    {
        var id = (await Host.Run<CreateSalesInvoiceCommand, Result<Guid>>(
            s.Owner, new CreateSalesInvoiceCommand(s.Branch, s.Customer, Today, null, s.Warehouse, null, [new SalesInvoiceLine(s.Product, null, await Pcs(s), quantity, null, 0m, s.Vat, null)]), s.Activity)).Value;
        (await Host.Run<IssueSalesInvoiceCommand, Result>(s.Owner, new IssueSalesInvoiceCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
        return id;
    }

    private async Task<Guid> Pcs(Scene s) =>
        (await Host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(s.Owner, new ListUnitsQuery(), s.Activity)).Value.Single(u => u.Code == "PCS").Id;

    private int _sessions;

    private async Task<Result<InitiatedOnlinePayment>> Initiate(Scene s, Guid invoice)
    {
        var session = $"sess_{Interlocked.Increment(ref _sessions)}";
        _provider.Answer("checkout/session", $$$"""{"success":true,"code":2004,"data":{"session_id":"{{{session}}}"}}""", HttpMethod.Post);
        return await Host.Run<InitiateOnlinePaymentCommand, Result<InitiatedOnlinePayment>>(
            s.Owner, new InitiateOnlinePaymentCommand(invoice, "THAWANI", new Uri("https://shop.example/pay/return"), new Uri("https://shop.example/pay/cancel")), s.Activity);
    }

    private Task<Result<OnlinePaymentView>> Status(Scene s, string reference) =>
        Host.Run<GetOnlinePaymentQuery, Result<OnlinePaymentView>>(s.Owner, new GetOnlinePaymentQuery(reference), s.Activity);

    private Task<Result<SalesInvoiceView>> Invoice(Scene s, Guid id) => Host.Run<GetSalesInvoiceQuery, Result<SalesInvoiceView>>(s.Owner, new GetSalesInvoiceQuery(id), s.Activity);

    private async Task<FinancialAccountSummary> Account(Scene s) =>
        (await Host.Run<ListFinancialAccountsQuery, Result<IReadOnlyList<FinancialAccountSummary>>>(s.Owner, new ListFinancialAccountsQuery(), s.Activity)).Value.Single(a => a.Id == s.Bank);

    private static string Paid(string reference, long amountBaisa = 31500, string currency = "OMR", string? paymentId = "", string? eventId = null)
    {
        var data = new JsonObject
        {
            ["session_id"] = "sess_" + reference,
            ["client_reference_id"] = reference,
            ["payment_status"] = "paid",
            ["total_amount"] = amountBaisa,
            ["currency"] = currency,
        };
        paymentId = paymentId == string.Empty ? "pay_" + reference : paymentId;
        if (paymentId is not null)
        {
            data["payment_id"] = paymentId;
        }

        var root = new JsonObject { ["event_type"] = "checkout.completed", ["data"] = data };
        if (eventId is not null)
        {
            root["id"] = eventId;
        }

        return root.ToJsonString();
    }

    private static string Unpaid(string reference, string status) =>
        new JsonObject
        {
            ["event_type"] = "checkout.completed",
            ["data"] = new JsonObject { ["session_id"] = "sess_" + reference, ["client_reference_id"] = reference, ["payment_status"] = status, ["total_amount"] = 31500, ["currency"] = "OMR" },
        }.ToJsonString();

    /// <summary>Delivers a webhook the way the Api host does: no signed-in user, the system actor, a raw body and headers.</summary>
    private async Task<WebhookResult> Deliver(
        string body, string? secret = null, TimeSpan? age = null, bool sign = true, string? signedBody = null, string gateway = "THAWANI", string? providerSays = null)
    {
        string? reference = null;
        try
        {
            reference = JsonNode.Parse(body)?["data"]?["client_reference_id"]?.GetValue<string>();
        }
        catch (System.Text.Json.JsonException)
        {
        }

        var knownSecret = secret ?? (reference is null ? null : await SecretForAsync(reference)) ?? WebhookSecret;
        if (reference is not null)
        {
            await ScriptProviderAsync(reference, providerSays);
        }

        var timestamp = (DateTimeOffset.UtcNow - (age ?? TimeSpan.Zero)).ToUnixTimeSeconds().ToString();
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Thawani-Timestamp"] = timestamp };
        if (sign)
        {
            headers["Thawani-Signature"] = ThawaniProvider.Sign(knownSecret, timestamp, signedBody ?? body);
        }

        using var scope = WebhookScope();
        return await scope.ServiceProvider.GetRequiredService<PaymentWebhookProcessor>().ProcessAsync(gateway, body, headers);
    }

    /// <summary>
    /// The provider's side of a payment, as the status call reports it. By default it is truthful and agrees with what the test sells (31.500 OMR, paid);
    /// a test passes its own answer to say otherwise.
    /// </summary>
    private async Task ScriptProviderAsync(string reference, string? providerSays)
    {
        await using var db = _fixture.Create(null).Db;
        var session = await db.Set<OnlinePaymentTransaction>().IgnoreQueryFilters().Where(t => t.Reference == reference).Select(t => t.ProviderSessionId).FirstOrDefaultAsync();
        if (session is null)
        {
            return;
        }

        _provider.Answer(
            $"checkout/session/{session}",
            providerSays ?? $$$"""{"success":true,"data":{"session_id":"{{{session}}}","payment_status":"paid","total_amount":"31500","client_reference_id":"{{{reference}}}","invoice":"inv_{{{reference}}}"}}""");
        _provider.Answer("payments", $$$"""{"success":true,"data":[{"payment_id":"pay_{{{reference}}}","status":"successful"}]}""");
    }

    private async Task<string?> SecretForAsync(string reference)
    {
        await using var db = _fixture.Create(null).Db;
        var activity = await db.Set<OnlinePaymentTransaction>().IgnoreQueryFilters().Where(t => t.Reference == reference).Select(t => t.ActivityId).FirstOrDefaultAsync();
        return activity != Guid.Empty && _webhookSecrets.TryGetValue(activity, out var found) ? found : null;
    }

    private IServiceScope WebhookScope()
    {
        var scope = Host.Scope(Guid.NewGuid());
        scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>().HttpContext!.Items[Actors.SystemRequestItem] = true;
        return scope;
    }

    private async Task<List<PaymentWebhookEvent>> EventsAsync()
    {
        await using var db = _fixture.Create(null).Db;
        return await db.Set<PaymentWebhookEvent>().AsNoTracking().Where(e => e.ReceivedAtUtc >= _start).OrderBy(e => e.ReceivedAtUtc).ToListAsync();
    }

    private async Task ChangeActivity(Scene s, Func<Activity, Result> transition)
    {
        await using var db = _fixture.Create(null).Db;
        transition(await db.Set<Activity>().SingleAsync(a => a.Id == s.Activity)).IsSuccess.ShouldBeTrue();
        await db.SaveChangesAsync();
    }

    private async Task Age(Scene s, params Guid[] transactions)
    {
        await using var db = _fixture.Create(s.Activity).Db;
        foreach (var id in transactions)
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE [finance].[OnlinePaymentTransaction] SET [ExpiresAtUtc] = DATEADD(HOUR, -1, SYSUTCDATETIME()) WHERE [Id] = {0}", id);
        }
    }

    private async Task<Guid> AddMember(Guid activity, string systemRole)
    {
        var user = await _fixture.NewUser();
        await using var db = _fixture.Create(activity).Db;
        var role = await db.Set<Role>().SingleAsync(r => r.SystemRoleKey == systemRole);
        var membership = ActivityMembership.Member(user, BranchScope.All);
        db.Add(membership);
        membership.AssignRole(role.Id, _fixture.Clock.UtcNow.UtcDateTime, _fixture.User.UserId);
        await db.SaveChangesAsync();
        return user;
    }

    /// <summary>The provider's side of the wire: answers by path, records every request, and can be told to fail.</summary>
    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly List<(string Path, HttpMethod? Method, string Json)> _answers = [];

        public List<RecordedRequest> Requests { get; } = [];

        public bool Fail { get; set; }

        public void Answer(string pathContains, string json, HttpMethod? method = null)
        {
            lock (_answers)
            {
                _answers.RemoveAll(a => a.Path == pathContains && a.Method == method);
                _answers.Add((pathContains, method, json));
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Fail)
            {
                throw new TaskCanceledException("The provider did not answer.");
            }

            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            var path = request.RequestUri!.PathAndQuery;
            lock (Requests)
            {
                Requests.Add(new RecordedRequest(request.Method, path, request.Headers.ToDictionary(h => h.Key, h => string.Join(',', h.Value), StringComparer.OrdinalIgnoreCase), body));
            }

            string? json;
            lock (_answers)
            {
                json = _answers.LastOrDefault(a => path.Contains(a.Path, StringComparison.Ordinal) && (a.Method is null || a.Method == request.Method)).Json;
            }

            return json is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private sealed record RecordedRequest(HttpMethod Method, string Path, Dictionary<string, string> Headers, string Body);

    /// <summary>Every log line the host writes, so the suite can search them for secrets (R25).</summary>
    private sealed class LogCapture : ILoggerProvider
    {
        private readonly List<string> _lines = [];

        public int Count
        {
            get
            {
                lock (_lines)
                {
                    return _lines.Count;
                }
            }
        }

        public string Text
        {
            get
            {
                lock (_lines)
                {
                    return string.Join('\n', _lines);
                }
            }
        }

        public ILogger CreateLogger(string categoryName) => new Capture(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class Capture(LogCapture owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (owner._lines)
                {
                    owner._lines.Add($"{category}: {formatter(state, exception)} {exception}");
                }
            }
        }
    }
}
