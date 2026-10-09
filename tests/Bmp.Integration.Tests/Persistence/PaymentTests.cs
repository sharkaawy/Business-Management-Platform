using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Finance;
using Bmp.Application.Purchasing;
using Bmp.Application.Sales;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Platform;
using Bmp.Domain.Sales;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>PAY-1..6, PAY-8 (the caps), INV-10: receipts, supplier payments, allocation, over-payment and the database lines behind them.</summary>
public sealed class PaymentTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private static readonly DateOnly Today = new(2026, 10, 7);

    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task A_cash_receipt_posts_to_the_account_and_settles_the_invoice_it_is_allocated_to()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 10m); // 157.500

        var id = (await Receive(s, 100m, [new AllocationInput(invoice, 100m)])).Value;

        var payment = (await Payment(s, id)).Value;
        (payment.DisplayNumber, payment.Status, payment.Amount, payment.AllocatedAmount, payment.Unallocated).ShouldBe(("PAY-000001", PaymentStatus.Successful, 100m, 100m, 0m));
        payment.Allocations.Single().InvoiceNumber.ShouldBe((await Invoice(s, invoice)).Value.DisplayNumber);
        var sale = (await Invoice(s, invoice)).Value;
        (sale.PaidAmount, sale.Balance).ShouldBe((100m, 57.5m));
        (await Account(s, s.Cash)).CurrentBalance.ShouldBe(100m);
    }

    [Fact]
    public async Task An_over_payment_keeps_its_remainder_unallocated_until_it_is_used_on_another_invoice()
    {
        var s = await Setup();
        var first = await IssuedInvoice(s, 2m); // 31.500
        var second = await IssuedInvoice(s, 2m); // 31.500

        (await Receive(s, 50m, [new AllocationInput(first, 40m)])).Error!.Code.ShouldBe("PAY-6"); // more than the invoice owes
        var id = (await Receive(s, 50m, [new AllocationInput(first, 31.5m)])).Value;

        var payment = (await Payment(s, id)).Value;
        (payment.AllocatedAmount, payment.Unallocated).ShouldBe((31.5m, 18.5m));
        (await Invoice(s, first)).Value.Balance.ShouldBe(0m);
        (await _host.Run<ListPaymentsQuery, Result<IReadOnlyList<PaymentSummary>>>(s.Manager, new ListPaymentsQuery(OnlyUnallocated: true), s.Activity)).Value.Select(p => p.Id).ShouldBe([id]);

        (await Allocate(s, id, second, 20m)).Error!.Code.ShouldBe("PAY-6"); // only 18.5 left
        (await Allocate(s, id, second, 18.5m)).IsSuccess.ShouldBeTrue();
        (await Invoice(s, second)).Value.Balance.ShouldBe(13m);
        (await Payment(s, id)).Value.Unallocated.ShouldBe(0m);
        (await Allocate(s, id, second, 1m)).Error!.Code.ShouldBe("PAY-6");
    }

    [Fact]
    public async Task A_payment_settles_only_its_own_customers_issued_invoices()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m);
        var other = (await _host.Run<CreateCustomerCommand, Result<Guid>>(
            s.Owner, new CreateCustomerCommand(new PartyInput("CUS2", "Other", null, null, null, null, null, null, null, null), CustomerType.Individual, null), s.Activity)).Value;
        var id = (await Receive(s, 10m, null)).Value;
        var theirs = (await _host.Run<ReceivePaymentCommand, Result<Guid>>(
            s.Manager, new ReceivePaymentCommand(other, s.Branch, s.Cash, PaymentMethodKind.Cash, 10m, Today, null, null, null, null, null), s.Activity)).Value;

        (await Allocate(s, theirs, invoice, 5m)).Error!.Code.ShouldBe("PAY-6");
        (await Allocate(s, id, Guid.NewGuid(), 5m)).Error!.Type.ShouldBe(ErrorType.NotFound);
        var draft = (await _host.Run<CreateSalesInvoiceCommand, Result<Guid>>(
            s.Manager, new CreateSalesInvoiceCommand(s.Branch, s.Customer, Today, null, s.Warehouse, null, [new SalesInvoiceLine(s.Product, null, await Pcs(s), 1m, null, 0m, s.Vat, null)]), s.Activity)).Value;
        (await Allocate(s, id, draft, 5m)).Error!.Code.ShouldBe("PAY-6"); // a draft is not owed yet
        (await Allocate(s, id, invoice, 0m)).Error!.Code.ShouldBe("PAY-6");
    }

    [Fact]
    public async Task A_cheque_waits_pending_with_no_effect_until_it_clears()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m);

        (await Receive(s, 20m, null, PaymentMethodKind.Cheque, s.Bank, null, null)).Error!.Type.ShouldBe(ErrorType.Validation); // number and due date are required
        var id = (await Receive(s, 20m, null, PaymentMethodKind.Cheque, s.Bank, "CH-77", Today.AddDays(5))).Value;

        (await Payment(s, id)).Value.Status.ShouldBe(PaymentStatus.Pending);
        (await Account(s, s.Bank)).CurrentBalance.ShouldBe(0m);
        (await Allocate(s, id, invoice, 10m)).Error!.Code.ShouldBe("PAY-4");
        (await Receive(s, 20m, [new AllocationInput(invoice, 10m)], PaymentMethodKind.Cheque, s.Bank, "CH-78", Today)).Error!.Code.ShouldBe("PAY-4");

        (await _host.Run<ClearChequeCommand, Result>(s.Manager, new ClearChequeCommand(id, true, Today), s.Activity)).IsSuccess.ShouldBeTrue();
        (await Account(s, s.Bank)).CurrentBalance.ShouldBe(20m);
        (await Allocate(s, id, invoice, 10m)).IsSuccess.ShouldBeTrue();
        (await _host.Run<ClearChequeCommand, Result>(s.Manager, new ClearChequeCommand(id, true, Today), s.Activity)).Error!.Code.ShouldBe("PAY-3");
        (await Account(s, s.Bank)).CurrentBalance.ShouldBe(20m);
    }

    [Fact]
    public async Task A_bounced_cheque_never_touches_the_account()
    {
        var s = await Setup();
        var id = (await Receive(s, 20m, null, PaymentMethodKind.Cheque, s.Bank, "CH-9", Today)).Value;

        (await _host.Run<ClearChequeCommand, Result>(s.Manager, new ClearChequeCommand(id, false, null), s.Activity)).IsSuccess.ShouldBeTrue();

        (await Payment(s, id)).Value.Status.ShouldBe(PaymentStatus.Failed);
        (await Account(s, s.Bank)).CurrentBalance.ShouldBe(0m);
    }

    [Fact]
    public async Task A_payment_to_a_supplier_takes_from_the_account_and_settles_the_purchase_invoice()
    {
        var s = await Setup();
        await Receive(s, 500m, null); // funds the cash box: 500.000

        var id = (await _host.Run<DisbursePaymentCommand, Result<Guid>>(
            s.Manager, new DisbursePaymentCommand(s.Supplier, s.Branch, s.Cash, PaymentMethodKind.Cash, 300m, Today, null, null, null, null, [new AllocationInput(s.PurchaseInvoice, 250m)]), s.Activity)).Value;

        var payment = (await Payment(s, id)).Value;
        (payment.PaymentType, payment.PartyType, payment.AllocatedAmount, payment.Unallocated).ShouldBe((PaymentType.Disbursement, PaymentPartyType.Supplier, 250m, 50m));
        (await Account(s, s.Cash)).CurrentBalance.ShouldBe(200m);
        await using var db = fixture.Create(s.Activity).Db;
        var purchase = await db.Set<Bmp.Domain.Purchasing.PurchaseInvoice>().SingleAsync(i => i.Id == s.PurchaseInvoice);
        (purchase.PaidAmount.Amount, purchase.Balance.Amount).ShouldBe((250m, 10250m));
    }

    [Fact]
    public async Task A_supplier_payment_cannot_settle_a_sales_invoice_and_a_receipt_cannot_settle_a_purchase_invoice()
    {
        var s = await Setup();
        var sale = await IssuedInvoice(s, 2m);
        var supplierPaid = (await _host.Run<DisbursePaymentCommand, Result<Guid>>(
            s.Manager, new DisbursePaymentCommand(s.Supplier, s.Branch, s.Cash, PaymentMethodKind.Cash, 10m, Today, null, null, null, null, null), s.Activity)).Value;
        var received = (await Receive(s, 10m, null)).Value;

        (await Allocate(s, supplierPaid, sale, 5m)).Error!.Type.ShouldBe(ErrorType.NotFound); // looked up among purchase invoices
        (await Allocate(s, received, s.PurchaseInvoice, 5m)).Error!.Type.ShouldBe(ErrorType.NotFound); // looked up among sales invoices
    }

    [Fact]
    public async Task An_account_must_suit_the_method_the_branch_and_the_date_must_not_be_in_the_future()
    {
        var s = await Setup();

        (await Receive(s, 10m, null, PaymentMethodKind.Cash, s.Bank, null, null)).Error!.Code.ShouldBe("PAY-2"); // cash goes to a cash account
        (await Receive(s, 10m, null, PaymentMethodKind.Card, s.Cash, null, null)).Error!.Code.ShouldBe("PAY-2"); // card goes to a bank account
        (await Receive(s, 10m, null, PaymentMethodKind.Online, s.Cash, null, null)).Error!.Type.ShouldBe(ErrorType.Validation); // gateways only (Phase 8)
        (await Receive(s, 0m, null)).Error!.Type.ShouldBe(ErrorType.Validation);
        (await _host.Run<ReceivePaymentCommand, Result<Guid>>(
            s.Manager, new ReceivePaymentCommand(s.Customer, s.Branch, s.Cash, PaymentMethodKind.Cash, 10m, new DateOnly(2099, 1, 1), null, null, null, null, null), s.Activity))
            .Error!.Type.ShouldBe(ErrorType.Validation); // PAY-9
        (await Receive(s, 10m, null, PaymentMethodKind.Cash, Guid.NewGuid(), null, null)).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await Account(s, s.Cash)).CurrentBalance.ShouldBe(0m);
    }

    [Fact]
    public async Task Parallel_allocations_of_the_same_payment_cannot_pass_its_amount()
    {
        var s = await Setup();
        var first = await IssuedInvoice(s, 2m);
        var second = await IssuedInvoice(s, 2m);
        var id = (await Receive(s, 40m, null)).Value;

        var results = await Task.WhenAll(Allocate(s, id, first, 30m), Allocate(s, id, second, 30m));

        results.Count(r => r.IsSuccess).ShouldBe(1);
        (await Payment(s, id)).Value.AllocatedAmount.ShouldBe(30m);
    }

    [Fact]
    public async Task Parallel_payments_against_one_invoice_cannot_pay_it_twice()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m); // 31.500
        var a = (await Receive(s, 31.5m, null)).Value;
        var b = (await Receive(s, 31.5m, null)).Value;

        var results = await Task.WhenAll(Allocate(s, a, invoice, 31.5m), Allocate(s, b, invoice, 31.5m));

        results.Count(r => r.IsSuccess).ShouldBe(1);
        (await Invoice(s, invoice)).Value.Balance.ShouldBe(0m);
    }

    [Fact]
    public async Task The_database_itself_refuses_over_allocation_and_over_payment_whatever_wrote_it()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m); // 31.500
        var id = (await Receive(s, 10m, null)).Value;

        // R22: even raw SQL cannot push the allocated sum past the payment, the refunds past the payment, or the paid sum past the invoice.
        await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => Sql(s, "UPDATE [finance].[Payment] SET [AllocatedAmount] = 10.001 WHERE [Id] = {0}", id));
        await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => Sql(s, "UPDATE [finance].[Payment] SET [RefundedAmount] = 10.001 WHERE [Id] = {0}", id));
        await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => Sql(s, "UPDATE [finance].[Payment] SET [AllocatedAmount] = -1 WHERE [Id] = {0}", id));
        await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => Sql(s, "UPDATE [sales].[Invoice] SET [PaidAmount] = 31.501 WHERE [Id] = {0}", invoice));
        await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => Sql(s, "UPDATE [finance].[Payment] SET [Amount] = 0 WHERE [Id] = {0}", id));
        await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => Sql(s, "UPDATE [finance].[Payment] SET [CustomerId] = NULL WHERE [Id] = {0}", id)); // a payment has exactly one party
        await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => Sql(s, "UPDATE [finance].[Payment] SET [FinancialAccountId] = NULL WHERE [Id] = {0}", id)); // PAY-2
        (await Payment(s, id)).Value.AllocatedAmount.ShouldBe(0m);
    }

    [Fact]
    public async Task Allocations_name_exactly_one_matching_target_and_a_payment_total_equals_its_allocations()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m);
        var id = (await Receive(s, 20m, [new AllocationInput(invoice, 5m)])).Value;
        await Allocate(s, id, invoice, 6m);

        await using var db = fixture.Create(s.Activity).Db;
        var allocations = await db.Set<PaymentAllocation>().Where(a => a.PaymentId == id).ToListAsync();
        allocations.Sum(a => a.Amount.Amount).ShouldBe(11m);
        (await db.Set<Payment>().SingleAsync(p => p.Id == id)).AllocatedAmount.Amount.ShouldBe(11m);
        await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => Sql(s, "UPDATE [finance].[PaymentAllocation] SET [PurchaseInvoiceId] = [SalesInvoiceId] WHERE [PaymentId] = {0}", id));
    }

    [Fact]
    public async Task Roles_and_Activities_limit_payments()
    {
        var s = await Setup();
        var other = await Setup();
        var id = (await Receive(s, 10m, null)).Value;

        (await _host.Run<DisbursePaymentCommand, Result<Guid>>(
            s.Cashier, new DisbursePaymentCommand(s.Supplier, s.Branch, s.Cash, PaymentMethodKind.Cash, 1m, Today, null, null, null, null, null), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        (await _host.Run<ReceivePaymentCommand, Result<Guid>>(
            s.Storekeeper, new ReceivePaymentCommand(s.Customer, s.Branch, s.Cash, PaymentMethodKind.Cash, 1m, Today, null, null, null, null, null), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        (await _host.Run<CreateFinancialAccountCommand, Result<Guid>>(
            s.Cashier, new CreateFinancialAccountCommand(FinancialAccountType.Cash, null, "X", "X", null, null, null, null, 0m), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        (await Payment(other, id)).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await _host.Run<AllocatePaymentCommand, Result>(other.Manager, new AllocatePaymentCommand(id, Guid.NewGuid(), 1m), other.Activity)).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public async Task Accounts_need_a_unique_code_and_bank_details()
    {
        var s = await Setup();

        (await CreateAccount(s, FinancialAccountType.Cash, "CASH")).Error!.Type.ShouldBe(ErrorType.Conflict);
        (await _host.Run<CreateFinancialAccountCommand, Result<Guid>>(
            s.Owner, new CreateFinancialAccountCommand(FinancialAccountType.Bank, null, "B2", "No details", null, null, null, null, 0m), s.Activity)).Error!.Type.ShouldBe(ErrorType.Validation);
        var accounts = (await _host.Run<ListFinancialAccountsQuery, Result<IReadOnlyList<FinancialAccountSummary>>>(s.Manager, new ListFinancialAccountsQuery(), s.Activity)).Value;
        accounts.Select(a => a.Code).ShouldBe(["BANK", "CASH"]);
    }

    [Fact]
    public async Task A_refund_comes_out_of_the_unallocated_part_first_and_is_its_own_opposite_payment()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m); // 31.500
        var id = (await Receive(s, 50m, [new AllocationInput(invoice, 31.5m)])).Value; // 18.5 unallocated

        (await Refund(s, id, 5m, null)).Error!.Type.ShouldBe(ErrorType.Validation); // a reason is mandatory
        var refundId = (await Refund(s, id, 10m, "Overpaid")).Value;

        var original = (await Payment(s, id)).Value;
        (original.Status, original.RefundedAmount, original.AllocatedAmount, original.Unallocated).ShouldBe((PaymentStatus.PartiallyRefunded, 10m, 31.5m, 8.5m));
        var refund = (await Payment(s, refundId)).Value;
        (refund.PaymentType, refund.Amount, refund.RefundOfPaymentId, refund.Reason).ShouldBe((PaymentType.Disbursement, 10m, id, "Overpaid"));
        (await Invoice(s, invoice)).Value.Balance.ShouldBe(0m);
        (await Account(s, s.Cash)).CurrentBalance.ShouldBe(40m); // 50 in, 10 out
        (await Allocate(s, refundId, invoice, 1m)).Error!.Code.ShouldBe("PAY-6"); // a refund settles nothing
        (await Refund(s, refundId, 1m, "Again")).Error!.Code.ShouldBe("PAY-8"); // and cannot itself be refunded
    }

    [Fact]
    public async Task A_refund_past_the_unallocated_part_reverses_allocations_and_the_invoice_owes_again()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m); // 31.500
        var id = (await Receive(s, 40m, [new AllocationInput(invoice, 31.5m)])).Value; // 8.5 unallocated

        (await Refund(s, id, 41m, "Too much")).Error!.Code.ShouldBe("PAY-8"); // more than the payment
        (await Refund(s, id, 20m, "Customer returned goods")).IsSuccess.ShouldBeTrue(); // 8.5 free + 11.5 from the allocation

        var original = (await Payment(s, id)).Value;
        (original.RefundedAmount, original.AllocatedAmount, original.Unallocated).ShouldBe((20m, 20m, 0m));
        (await Invoice(s, invoice)).Value.Balance.ShouldBe(11.5m);
        await using var db = fixture.Create(s.Activity).Db;
        var allocations = await db.Set<PaymentAllocation>().Where(a => a.PaymentId == id).ToListAsync();
        allocations.Sum(a => a.Amount.Amount).ShouldBe(20m); // 31.5 - 31.5 (reversal) + 20 (re-allocated)
        allocations.Count(a => a.ReversalOfAllocationId != null).ShouldBe(1);

        (await Refund(s, id, 20.001m, "Rest")).Error!.Code.ShouldBe("PAY-8");
        (await Refund(s, id, 20m, "Rest")).IsSuccess.ShouldBeTrue();
        (await Payment(s, id)).Value.Status.ShouldBe(PaymentStatus.Refunded);
        (await Invoice(s, invoice)).Value.Balance.ShouldBe(31.5m);
        (await Allocate(s, id, invoice, 1m)).Error!.Code.ShouldBe("PAY-4");
    }

    [Fact]
    public async Task Refunding_a_supplier_payment_is_a_receipt_from_the_supplier()
    {
        var s = await Setup();
        await Receive(s, 500m, null);
        var id = (await _host.Run<DisbursePaymentCommand, Result<Guid>>(
            s.Manager, new DisbursePaymentCommand(s.Supplier, s.Branch, s.Cash, PaymentMethodKind.Cash, 300m, Today, null, null, null, null, [new AllocationInput(s.PurchaseInvoice, 300m)]), s.Activity)).Value;

        var refundId = (await Refund(s, id, 100m, "Supplier credit note")).Value;

        var refund = (await Payment(s, refundId)).Value;
        (refund.PaymentType, refund.PartyType).ShouldBe((PaymentType.Receipt, PaymentPartyType.Supplier));
        (await Account(s, s.Cash)).CurrentBalance.ShouldBe(300m); // 500 - 300 + 100
        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<Bmp.Domain.Purchasing.PurchaseInvoice>().SingleAsync(i => i.Id == s.PurchaseInvoice)).PaidAmount.Amount.ShouldBe(200m);
    }

    [Fact]
    public async Task Voiding_reverses_the_allocations_and_the_account_and_needs_a_reason()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m);
        var id = (await Receive(s, 40m, [new AllocationInput(invoice, 31.5m)])).Value;

        (await Void(s, id, " ")).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Void(s, id, "Entered twice")).IsSuccess.ShouldBeTrue();

        var payment = (await Payment(s, id)).Value;
        (payment.Status, payment.AllocatedAmount, payment.Reason).ShouldBe((PaymentStatus.Voided, 0m, "Entered twice"));
        (await Invoice(s, invoice)).Value.Balance.ShouldBe(31.5m);
        (await Account(s, s.Cash)).CurrentBalance.ShouldBe(0m);
        (await Void(s, id, "Again")).Error!.Code.ShouldBe("PAY-7");
        (await Refund(s, id, 1m, "No")).Error!.Code.ShouldBe("PAY-8");
        (await Allocate(s, id, invoice, 1m)).Error!.Code.ShouldBe("PAY-4");
    }

    [Fact]
    public async Task A_partly_refunded_payment_cannot_be_voided_and_a_pending_cheque_cannot_be_reversed()
    {
        var s = await Setup();
        var id = (await Receive(s, 40m, null)).Value;
        await Refund(s, id, 5m, "Part");
        var cheque = (await Receive(s, 20m, null, PaymentMethodKind.Cheque, s.Bank, "CH-1", Today)).Value;

        (await Void(s, id, "Wrong")).Error!.Code.ShouldBe("PAY-7");
        (await Void(s, cheque, "Wrong")).Error!.Code.ShouldBe("PAY-7");
        (await Refund(s, cheque, 5m, "Wrong")).Error!.Code.ShouldBe("PAY-8");
    }

    [Fact]
    public async Task Refund_and_void_have_their_own_permissions_and_a_cashier_has_neither()
    {
        var s = await Setup();
        var id = (await Receive(s, 40m, null)).Value;

        (await _host.Run<RefundPaymentCommand, Result<Guid>>(s.Cashier, new RefundPaymentCommand(id, 1m, "x", s.Cash, PaymentMethodKind.Cash, null), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        (await _host.Run<VoidPaymentCommand, Result>(s.Cashier, new VoidPaymentCommand(id, "x"), s.Activity)).Error!.Code.ShouldBe("ROL-6");
    }

    [Fact]
    public async Task The_database_refuses_allocations_plus_refunds_past_the_payment_and_a_reasonless_void()
    {
        var s = await Setup();
        var id = (await Receive(s, 10m, null)).Value;

        await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => Sql(s, "UPDATE [finance].[Payment] SET [AllocatedAmount] = 6, [RefundedAmount] = 5 WHERE [Id] = {0}", id));
        await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => Sql(s, "UPDATE [finance].[Payment] SET [Status] = 'Voided' WHERE [Id] = {0}", id));
    }

    private Task<Result<Guid>> Refund(Scene s, Guid payment, decimal amount, string? reason) =>
        _host.Run<RefundPaymentCommand, Result<Guid>>(s.Manager, new RefundPaymentCommand(payment, amount, reason, s.Cash, PaymentMethodKind.Cash, null), s.Activity);

    private Task<Result> Void(Scene s, Guid payment, string? reason) =>
        _host.Run<VoidPaymentCommand, Result>(s.Owner, new VoidPaymentCommand(payment, reason), s.Activity);

    [Fact]
    public async Task Payment_posting_keeps_the_invoice_status_in_step_in_both_directions()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m); // 31.500
        (await Invoice(s, invoice)).Value.Status.ShouldBe(SalesInvoiceStatus.Issued);

        var id = (await Receive(s, 31.5m, [new AllocationInput(invoice, 10m)])).Value;
        (await Invoice(s, invoice)).Value.Status.ShouldBe(SalesInvoiceStatus.PartiallyPaid);

        (await Allocate(s, id, invoice, 21.5m)).IsSuccess.ShouldBeTrue();
        (await Invoice(s, invoice)).Value.Status.ShouldBe(SalesInvoiceStatus.Paid);
        (await _host.Run<CancelSalesInvoiceCommand, Result>(s.Manager, new CancelSalesInvoiceCommand(invoice, "Wrong"), s.Activity)).Error!.Code.ShouldBe("INV-6");

        (await Refund(s, id, 5m, "Part")).IsSuccess.ShouldBeTrue(); // reverses the newest allocation and re-allocates the rest
        (await Invoice(s, invoice)).Value.Status.ShouldBe(SalesInvoiceStatus.PartiallyPaid);

        (await Void(s, id, "Mistake")).Error!.Code.ShouldBe("PAY-7"); // partly refunded
        var other = (await Receive(s, 10m, [new AllocationInput(invoice, 5m)])).Value;
        (await Void(s, other, "Mistake")).IsSuccess.ShouldBeTrue();
        (await Invoice(s, invoice)).Value.Status.ShouldBe(SalesInvoiceStatus.PartiallyPaid);
        (await Refund(s, id, 26.5m, "All the rest")).IsSuccess.ShouldBeTrue();
        (await Invoice(s, invoice)).Value.Status.ShouldBe(SalesInvoiceStatus.Issued);
    }

    [Fact]
    public async Task A_partly_paid_invoice_still_takes_returns_and_can_be_overdue()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m);
        await Receive(s, 10m, [new AllocationInput(invoice, 10m)]);

        var view = (await Invoice(s, invoice)).Value;
        view.Status.ShouldBe(SalesInvoiceStatus.PartiallyPaid);
        (await _host.Run<IssuePriceAdjustmentCommand, Result<Guid>>(s.Manager, new IssuePriceAdjustmentCommand(invoice, view.Lines.Single().Id, 1m, "Goodwill", Today), s.Activity)).IsSuccess.ShouldBeTrue();
        (await _host.Run<ListSalesInvoicesQuery, Result<IReadOnlyList<SalesInvoiceSummary>>>(s.Manager, new ListSalesInvoicesQuery(SalesInvoiceStatus.PartiallyPaid), s.Activity)).Value.Select(i => i.Id).ShouldBe([invoice]);
    }

    [Fact]
    public async Task Receivables_ageing_buckets_open_balances_by_days_past_due_and_ignores_paid_invoices()
    {
        var s = await Setup();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var old = await IssuedInvoiceDue(s, today.AddDays(-45)); // 31.500, 31-60 days late
        var future = await IssuedInvoiceDue(s, today.AddDays(10)); // 31.500, not due
        var paid = await IssuedInvoiceDue(s, today.AddDays(-100));
        await Receive(s, 10m, [new AllocationInput(old, 10m)]);
        await Receive(s, 31.5m, [new AllocationInput(paid, 31.5m)]);

        var report = (await _host.Run<AgeingQuery, Result<AgeingReport>>(s.Owner, new AgeingQuery(AgeingKind.Receivables), s.Activity)).Value;

        var row = report.Rows.Single();
        (row.PartyName, row.InvoiceCount).ShouldBe(("Zed", 2));
        (row.Buckets.NotDue, row.Buckets.Days1To30, row.Buckets.Days31To60, row.Buckets.Days61To90, row.Buckets.Over90).ShouldBe((31.5m, 0m, 21.5m, 0m, 0m));
        report.Totals.Total.ShouldBe(53m);
        (await _host.Run<AgeingQuery, Result<AgeingReport>>(s.Cashier, new AgeingQuery(AgeingKind.Receivables), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        _ = future;
    }

    [Fact]
    public async Task Payables_ageing_shows_what_is_owed_to_suppliers_after_payments()
    {
        var s = await Setup();
        await Receive(s, 500m, null);
        await _host.Run<DisbursePaymentCommand, Result<Guid>>(
            s.Manager, new DisbursePaymentCommand(s.Supplier, s.Branch, s.Cash, PaymentMethodKind.Cash, 500m, Today, null, null, null, null, [new AllocationInput(s.PurchaseInvoice, 500m)]), s.Activity);

        var report = (await _host.Run<AgeingQuery, Result<AgeingReport>>(s.Owner, new AgeingQuery(AgeingKind.Payables), s.Activity)).Value;

        report.Rows.Single().PartyName.ShouldBe("Acme");
        report.Totals.Total.ShouldBe(10000m); // 10 500 less 500
    }

    [Fact]
    public async Task The_cash_book_carries_the_opening_balance_and_a_running_balance_with_source_numbers()
    {
        var s = await Setup();
        var d7 = new DateOnly(2026, 10, 7);
        var d8 = new DateOnly(2026, 10, 8);
        await _host.Run<ReceivePaymentCommand, Result<Guid>>(s.Manager, new ReceivePaymentCommand(s.Customer, s.Branch, s.Cash, PaymentMethodKind.Cash, 100m, d7, null, null, null, null, null), s.Activity);
        await _host.Run<ReceivePaymentCommand, Result<Guid>>(s.Manager, new ReceivePaymentCommand(s.Customer, s.Branch, s.Cash, PaymentMethodKind.Cash, 50m, d8, null, null, null, null, null), s.Activity);
        await _host.Run<DisbursePaymentCommand, Result<Guid>>(s.Manager, new DisbursePaymentCommand(s.Supplier, s.Branch, s.Cash, PaymentMethodKind.Cash, 30m, d8, null, null, null, null, null), s.Activity);

        var report = (await _host.Run<CashBookQuery, Result<CashBookReport>>(s.Owner, new CashBookQuery(s.Cash, d8, d8.AddDays(1)), s.Activity)).Value;

        (report.OpeningBalance, report.TotalIn, report.TotalOut, report.ClosingBalance).ShouldBe((100m, 50m, 30m, 120m));
        report.Lines.Select(l => (l.SourceNumber, l.In, l.Out, l.Balance)).ShouldBe([("PAY-000002", 50m, 0m, 150m), ("PAY-000003", 0m, 30m, 120m)]);
        (await _host.Run<CashBookQuery, Result<CashBookReport>>(s.Owner, new CashBookQuery(s.Cash, d8, d7), s.Activity)).Error!.Type.ShouldBe(ErrorType.Validation);
        (await _host.Run<CashBookQuery, Result<CashBookReport>>(s.Owner, new CashBookQuery(Guid.NewGuid(), d7, d8), s.Activity)).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    private async Task<Guid> IssuedInvoiceDue(Scene s, DateOnly due)
    {
        var id = (await _host.Run<CreateSalesInvoiceCommand, Result<Guid>>(
            s.Manager, new CreateSalesInvoiceCommand(s.Branch, s.Customer, due.AddDays(-5), due, s.Warehouse, null, [new SalesInvoiceLine(s.Product, null, await Pcs(s), 2m, null, 0m, s.Vat, null)]), s.Activity)).Value;
        (await _host.Run<IssueSalesInvoiceCommand, Result>(s.Manager, new IssueSalesInvoiceCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
        return id;
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Scene(
        Guid Activity, Guid Owner, Guid Manager, Guid Cashier, Guid Storekeeper, Guid Branch, Guid Warehouse, Guid Customer, Guid Supplier, Guid Product, Guid Vat, Guid Cash,
        Guid Bank, Guid PurchaseInvoice);

    /// <summary>An Activity with a cash box and a bank account, 100 pieces of "Item" at list price 15.000 + 5% VAT, and a posted purchase invoice of 10 500.000.</summary>
    private async Task<Scene> Setup()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Pay Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var warehouse = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single();
        var customer = (await _host.Run<CreateCustomerCommand, Result<Guid>>(
            owner, new CreateCustomerCommand(new PartyInput("CUS1", "Zed", null, "OM999", null, null, null, "Muscat", null, null), CustomerType.Business, null), activity)).Value;
        var supplier = (await _host.Run<CreateSupplierCommand, Result<Guid>>(
            owner, new CreateSupplierCommand(new PartyInput("SUP1", "Acme", null, null, null, null, null, null, null, null), null), activity)).Value;
        var taxes = (await _host.Run<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>(owner, new ListTaxesQuery(), activity)).Value;
        var scene = new Scene(
            activity, owner, await AddMember(activity, SystemRoles.Manager), await AddMember(activity, SystemRoles.Cashier), await AddMember(activity, SystemRoles.Storekeeper),
            warehouse.BranchId, warehouse.Id, customer, supplier, Guid.Empty, taxes.Single(t => t.Code == "VAT-STD").Id, Guid.Empty, Guid.Empty, Guid.Empty);
        var pcs = await Pcs(scene);
        var product = (await _host.Run<CreateProductCommand, Result<Guid>>(
            owner, new CreateProductCommand(new ProductInput(null, "Item", null, ProductType.Goods, null, pcs, null, true, null), null, 15m, null), activity)).Value;
        scene = scene with { Product = product };

        var purchase = (await _host.Run<CreatePurchaseInvoiceCommand, Result<Guid>>(
            scene.Manager, new CreatePurchaseInvoiceCommand(
                scene.Branch, supplier, "SI-1", Today, Today, null, scene.Warehouse, null, null,
                [new PurchaseInvoiceLine(product, null, pcs, 1000m, 10m, 0m, scene.Vat, null, null)]), activity)).Value;
        (await _host.Run<PostPurchaseInvoiceCommand, Result>(scene.Manager, new PostPurchaseInvoiceCommand(purchase), activity)).IsSuccess.ShouldBeTrue();

        var cash = (await CreateAccount(scene, FinancialAccountType.Cash, "CASH")).Value;
        var bank = (await CreateAccount(scene, FinancialAccountType.Bank, "BANK")).Value;
        return scene with { Cash = cash, Bank = bank, PurchaseInvoice = purchase };
    }

    private Task<Result<Guid>> CreateAccount(Scene s, FinancialAccountType type, string code) =>
        _host.Run<CreateFinancialAccountCommand, Result<Guid>>(
            s.Owner, new CreateFinancialAccountCommand(type, null, code, code, null, type == FinancialAccountType.Bank ? "Bank Muscat" : null, type == FinancialAccountType.Bank ? "123" : null, null, 0m), s.Activity);

    private async Task<Guid> Pcs(Scene s) =>
        (await _host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(s.Owner, new ListUnitsQuery(), s.Activity)).Value.Single(u => u.Code == "PCS").Id;

    private async Task<Guid> IssuedInvoice(Scene s, decimal quantity)
    {
        var id = (await _host.Run<CreateSalesInvoiceCommand, Result<Guid>>(
            s.Manager, new CreateSalesInvoiceCommand(s.Branch, s.Customer, Today, null, s.Warehouse, null, [new SalesInvoiceLine(s.Product, null, await Pcs(s), quantity, null, 0m, s.Vat, null)]), s.Activity)).Value;
        (await _host.Run<IssueSalesInvoiceCommand, Result>(s.Manager, new IssueSalesInvoiceCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
        return id;
    }

    private Task<Result<Guid>> Receive(
        Scene s, decimal amount, IReadOnlyList<AllocationInput>? allocations, PaymentMethodKind method = PaymentMethodKind.Cash, Guid? account = null, string? cheque = null,
        DateOnly? chequeDue = null) =>
        _host.Run<ReceivePaymentCommand, Result<Guid>>(
            s.Manager, new ReceivePaymentCommand(s.Customer, s.Branch, account ?? s.Cash, method, amount, Today, null, cheque, chequeDue, null, allocations), s.Activity);

    private Task<Result> Allocate(Scene s, Guid payment, Guid invoice, decimal amount) =>
        _host.Run<AllocatePaymentCommand, Result>(s.Manager, new AllocatePaymentCommand(payment, invoice, amount), s.Activity);

    private Task<Result<PaymentView>> Payment(Scene s, Guid id) => _host.Run<GetPaymentQuery, Result<PaymentView>>(s.Manager, new GetPaymentQuery(id), s.Activity);

    private Task<Result<SalesInvoiceView>> Invoice(Scene s, Guid id) => _host.Run<GetSalesInvoiceQuery, Result<SalesInvoiceView>>(s.Manager, new GetSalesInvoiceQuery(id), s.Activity);

    private async Task<FinancialAccountSummary> Account(Scene s, Guid id) =>
        (await _host.Run<ListFinancialAccountsQuery, Result<IReadOnlyList<FinancialAccountSummary>>>(s.Manager, new ListFinancialAccountsQuery(), s.Activity)).Value.Single(a => a.Id == id);

    private async Task Sql(Scene s, string sql, Guid id)
    {
        await using var db = fixture.Create(s.Activity).Db;
        await db.Database.ExecuteSqlRawAsync(sql, id);
    }

    private async Task<Guid> AddMember(Guid activity, string systemRole)
    {
        var user = await fixture.NewUser();
        await using var db = fixture.Create(activity).Db;
        var role = await db.Set<Role>().SingleAsync(r => r.SystemRoleKey == systemRole);
        var membership = ActivityMembership.Member(user, BranchScope.All);
        db.Add(membership);
        membership.AssignRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
        await db.SaveChangesAsync();
        return user;
    }
}
