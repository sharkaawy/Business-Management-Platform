using Bmp.Domain.Common;
using Bmp.Domain.Platform;

namespace Bmp.Domain.Tests.Platform;

/// <summary>SUB-1..8: subscription transitions.</summary>
public sealed class SubscriptionTests
{
    private static readonly DateTime Start = new(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Basic = Guid.NewGuid();
    private static readonly Guid Pro = Guid.NewGuid();

    [Fact]
    public void A_trial_starts_as_Trial_without_auto_renew_and_a_paid_plan_as_Active()
    {
        var trial = Subscription.Start(Basic, isTrial: true, Start, Start.AddDays(14), autoRenew: true);
        var paid = Subscription.Start(Basic, isTrial: false, Start, Start.AddMonths(1), autoRenew: true);

        trial.Status.ShouldBe(SubscriptionStatus.Trial);
        trial.AutoRenew.ShouldBeFalse();
        paid.Status.ShouldBe(SubscriptionStatus.Active);
        paid.AutoRenew.ShouldBeTrue();
        trial.IsCurrent.ShouldBeTrue();
    }

    [Fact]
    public void Grace_starts_only_after_the_end_and_lasts_seven_days()
    {
        var subscription = Trial();

        subscription.EnterGrace(Start.AddDays(13)).Error!.Code.ShouldBe("SUB-5");
        subscription.Status.ShouldBe(SubscriptionStatus.Trial);

        subscription.EnterGrace(Start.AddDays(14)).IsSuccess.ShouldBeTrue();
        subscription.Status.ShouldBe(SubscriptionStatus.GracePeriod);
        subscription.GraceEndsAtUtc.ShouldBe(Start.AddDays(21));
        subscription.IsCurrent.ShouldBeTrue(); // everything still works (SUB-5)
        subscription.EnterGrace(Start.AddDays(15)).IsFailure.ShouldBeTrue(); // not twice
    }

    [Fact]
    public void Expiry_needs_the_grace_period_to_end()
    {
        var subscription = Trial();
        subscription.Expire(Start.AddDays(30)).IsFailure.ShouldBeTrue(); // not in grace yet

        subscription.EnterGrace(Start.AddDays(14));
        subscription.Expire(Start.AddDays(20)).Error!.Code.ShouldBe("SUB-6");

        subscription.Expire(Start.AddDays(21)).IsSuccess.ShouldBeTrue();
        subscription.Status.ShouldBe(SubscriptionStatus.Expired);
        subscription.ExpiredAtUtc.ShouldBe(Start.AddDays(21));
        subscription.IsCurrent.ShouldBeFalse();
    }

    [Fact]
    public void A_renewal_before_expiry_extends_from_the_current_end()
    {
        var subscription = Paid(BillingCycle.Monthly);

        var plan = subscription.Renew(Start.AddDays(20), BillingCycle.Monthly);

        plan.Value.ShouldBe(Basic);
        subscription.EndAtUtc.ShouldBe(Start.AddMonths(2));
        subscription.StartAtUtc.ShouldBe(Start);
    }

    [Fact]
    public void A_renewal_after_expiry_starts_from_the_payment_date_and_clears_grace_and_expiry()
    {
        var subscription = Paid(BillingCycle.Monthly);
        subscription.EnterGrace(Start.AddMonths(1));
        subscription.Expire(Start.AddMonths(1).AddDays(7));
        var paidOn = Start.AddMonths(2);

        subscription.Renew(paidOn, BillingCycle.Yearly).IsSuccess.ShouldBeTrue();

        subscription.Status.ShouldBe(SubscriptionStatus.Active);
        subscription.StartAtUtc.ShouldBe(paidOn);
        subscription.EndAtUtc.ShouldBe(paidOn.AddYears(1));
        subscription.GraceEndsAtUtc.ShouldBeNull();
        subscription.ExpiredAtUtc.ShouldBeNull();
    }

    [Fact]
    public void A_trial_cannot_be_renewed()
    {
        Trial().Renew(Start, BillingCycle.Monthly).Error!.Code.ShouldBe("SUB-4");
    }

    [Fact]
    public void An_upgrade_applies_at_once_and_a_downgrade_waits_for_the_next_renewal()
    {
        var upgraded = Paid(BillingCycle.Monthly);
        upgraded.ChangePlan(Pro, immediate: true).IsSuccess.ShouldBeTrue();
        upgraded.PlanId.ShouldBe(Pro);
        upgraded.PendingPlanId.ShouldBeNull();

        var downgraded = Paid(BillingCycle.Monthly, plan: Pro);
        downgraded.ChangePlan(Basic, immediate: false).IsSuccess.ShouldBeTrue();
        downgraded.PlanId.ShouldBe(Pro);
        downgraded.PendingPlanId.ShouldBe(Basic);

        downgraded.Renew(Start.AddDays(25), BillingCycle.Monthly).Value.ShouldBe(Basic);
        downgraded.PlanId.ShouldBe(Basic);
        downgraded.PendingPlanId.ShouldBeNull();
    }

    [Fact]
    public void Changing_to_the_same_plan_is_a_validation_error_and_an_ended_subscription_cannot_change()
    {
        var subscription = Paid(BillingCycle.Monthly);
        subscription.ChangePlan(Basic, immediate: true).Error!.Type.ShouldBe(ErrorType.Validation);

        subscription.EnterGrace(Start.AddMonths(1));
        subscription.Expire(Start.AddMonths(1).AddDays(7));
        subscription.ChangePlan(Pro, immediate: true).IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void Cancelling_stops_auto_renew_but_keeps_the_subscription_usable()
    {
        var subscription = Paid(BillingCycle.Monthly);

        subscription.Cancel(Start.AddDays(3)).IsSuccess.ShouldBeTrue();

        subscription.AutoRenew.ShouldBeFalse();
        subscription.CancelledAtUtc.ShouldBe(Start.AddDays(3));
        subscription.IsCurrent.ShouldBeTrue();
    }

    private static Subscription Trial() => Subscription.Start(Basic, true, Start, Start.AddDays(14), false);

    private static Subscription Paid(BillingCycle cycle, Guid? plan = null) =>
        Subscription.Start(plan ?? Basic, false, Start, cycle == BillingCycle.Yearly ? Start.AddYears(1) : Start.AddMonths(1), true);
}
