using BusinessSaas.Api.Data;

namespace BusinessSaas.Api.Features;

public static class SubscriptionAccess
{
    public static bool CanOperate(BusinessSubscription subscription, DateTime now) =>
        ResolveStatus(subscription.Status, subscription.TrialEndsAtUtc, subscription.PaidStartsAtUtc,
            subscription.PaidEndsAtUtc, subscription.PaidPlanVersionId, now) is "Trial" or "Active";

    // Apply the same immutable-period entitlement rules to gateway and manual cash receipts.
    // A receipt may be recorded for review without changing access.
    internal static bool ApplyPaidPeriod(BusinessSubscription subscription, SubscriptionBillingDraft draft,
        DateTime fromUtc, DateTime untilUtc, DateTime now)
    {
        var startNow = fromUtc <= now && now < untilUtc &&
            (subscription.PaidEndsAtUtc is null || subscription.PaidEndsAtUtc <= fromUtc);
        var renewal = now < untilUtc && subscription.PaidEndsAtUtc == fromUtc &&
            subscription.PaidStartsAtUtc.HasValue &&
            subscription.PaidPlanVersionId == draft.PublishedPlanVersionId &&
            subscription.Status is "Active" or "Suspended";
        if (!startNow && !renewal) return false;
        subscription.PaidStartsAtUtc = renewal ? subscription.PaidStartsAtUtc : fromUtc;
        subscription.PaidEndsAtUtc = untilUtc;
        subscription.PaidPlanVersionId = draft.PublishedPlanVersionId;
        subscription.PlanCode = draft.PlanCode;
        if (subscription.Status == "Suspended") subscription.StatusBeforeSuspension = "Active";
        else subscription.Status = "Active";
        return true;
    }

    internal static string ResolveStatus(string? status, DateTime? trialEndsAtUtc,
        DateTime? paidStartsAtUtc, DateTime? paidEndsAtUtc, long? paidPlanVersionId, DateTime now) =>
        status switch
        {
            "Trial" => trialEndsAtUtc > now ? "Trial" : "TrialExpired",
            "Active" when paidStartsAtUtc <= now && paidEndsAtUtc > now && paidPlanVersionId.HasValue => "Active",
            "Suspended" => "Suspended",
            _ => "Inactive"
        };
}
