using Bmp.Domain.Common;
using Bmp.Domain.Platform;

namespace Bmp.Domain.Tests.Platform;

/// <summary>ACT-1..9, SUB-3: the Activity state machine.</summary>
public sealed class ActivityLifecycleTests
{
    private static readonly DateTime Now = new(2026, 10, 5, 8, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Admin = Guid.NewGuid();

    [Fact]
    public void A_new_Activity_is_pending_and_allows_no_transactions()
    {
        var activity = NewActivity();

        activity.Status.ShouldBe(ActivityStatus.PendingApproval);
        activity.AllowsSignIn.ShouldBeTrue();
        activity.AllowsTransactions.ShouldBeFalse();
    }

    [Fact]
    public void Approval_activates_and_records_who_and_when()
    {
        var activity = NewActivity();

        activity.Approve(Admin, Now).IsSuccess.ShouldBeTrue();

        activity.Status.ShouldBe(ActivityStatus.Active);
        activity.ApprovedBy.ShouldBe(Admin);
        activity.ApprovedAtUtc.ShouldBe(Now);
        activity.AllowsTransactions.ShouldBeTrue();
    }

    [Fact]
    public void Rejection_needs_a_reason_and_is_final()
    {
        var activity = NewActivity();

        activity.Reject("  ").Error!.Type.ShouldBe(ErrorType.Validation);
        activity.Status.ShouldBe(ActivityStatus.PendingApproval);

        activity.Reject("Invalid registration").IsSuccess.ShouldBeTrue();
        activity.Status.ShouldBe(ActivityStatus.Rejected);
        activity.StatusReason.ShouldBe("Invalid registration");
        activity.Approve(Admin, Now).IsFailure.ShouldBeTrue();
        activity.Reactivate().IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void Only_an_active_Activity_can_be_suspended_and_it_needs_a_reason()
    {
        var pending = NewActivity();
        pending.Suspend("x").IsFailure.ShouldBeTrue();

        var activity = Active();
        activity.Suspend(null).Error!.Type.ShouldBe(ErrorType.Validation);

        activity.Suspend("Unpaid").IsSuccess.ShouldBeTrue();
        activity.Status.ShouldBe(ActivityStatus.Suspended);
        activity.IsReadOnly.ShouldBeTrue();
        activity.AllowsTransactions.ShouldBeFalse();
        activity.AllowsSignIn.ShouldBeTrue();
        activity.AllowsExport(Now).ShouldBeTrue();
    }

    [Fact]
    public void Reactivation_restores_an_active_Activity_and_clears_the_reason()
    {
        var activity = Active();
        activity.Suspend("Unpaid");

        activity.Reactivate().IsSuccess.ShouldBeTrue();

        activity.Status.ShouldBe(ActivityStatus.Active);
        activity.StatusReason.ShouldBeNull();
        Active().Reactivate().IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void Cancellation_opens_a_90_day_export_window_then_archives()
    {
        var activity = Active();

        activity.Cancel(null, Now).Error!.Type.ShouldBe(ErrorType.Validation);
        activity.Cancel("Closing down", Now).IsSuccess.ShouldBeTrue();

        activity.Status.ShouldBe(ActivityStatus.Cancelled);
        activity.ExportWindowEndsAtUtc.ShouldBe(Now.AddDays(90));
        activity.AllowsSignIn.ShouldBeFalse();
        activity.AllowsExport(Now.AddDays(89)).ShouldBeTrue();
        activity.AllowsExport(Now.AddDays(91)).ShouldBeFalse();

        activity.Archive(Now.AddDays(89)).Error!.Code.ShouldBe("ACT-9");
        activity.Archive(Now.AddDays(90)).IsSuccess.ShouldBeTrue();
        activity.Status.ShouldBe(ActivityStatus.Archived);
        activity.ArchivedAtUtc.ShouldBe(Now.AddDays(90));
        activity.Archive(Now.AddDays(200)).IsSuccess.ShouldBeTrue(); // a second job run changes nothing
    }

    [Fact]
    public void A_suspended_Activity_can_be_cancelled()
    {
        var activity = Active();
        activity.Suspend("Unpaid");

        activity.Cancel("Owner request", Now).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void A_pending_or_rejected_Activity_cannot_be_cancelled_or_archived()
    {
        NewActivity().Cancel("x", Now).IsFailure.ShouldBeTrue();
        NewActivity().Archive(Now).IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void The_trial_is_granted_once_and_only_to_an_active_Activity()
    {
        NewActivity().StartTrial(Now).IsFailure.ShouldBeTrue();

        var activity = Active();
        activity.StartTrial(Now).IsSuccess.ShouldBeTrue();
        activity.TrialUsedAtUtc.ShouldBe(Now);
        activity.StartTrial(Now.AddDays(1)).Error!.Type.ShouldBe(ErrorType.Conflict);
    }

    private static Activity NewActivity() =>
        Activity.Register("Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM", "OMR", "Asia/Muscat", "ar-OM");

    private static Activity Active()
    {
        var activity = NewActivity();
        activity.Approve(Admin, Now);
        return activity;
    }
}
