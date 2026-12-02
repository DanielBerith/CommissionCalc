using CommissionCalc.Domain.Clawbacks;
using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Deals;
using CommissionCalc.Domain.Reps;

namespace CommissionCalc.Application.Deals;

/// <summary>Explains in one sentence how a refund was treated.</summary>
internal static class RefundOutcome
{
    public static string Describe(Deal deal, Refund refund, IReadOnlyList<Clawback> clawbacks, IReadOnlyDictionary<int, SalesRep> reps)
    {
        if (!refund.CreatesClawback)
        {
            return $"Period {deal.Period} is not locked, so the refund lowers the amount commission is paid on for {deal.Reference} "
                + $"to {Money.Format(deal.CommissionableAmount)}; run {deal.Period} again to update its statements.";
        }

        var refundPeriod = SalesPeriod.Of(refund.RefundDate);
        if (clawbacks.Count == 0)
        {
            return $"Period {deal.Period} is locked, but no rep earned commission on {deal.Reference} there, so nothing is clawed back.";
        }

        var parts = clawbacks.Select(c =>
            $"{reps.GetValueOrDefault(c.RepId)?.Code ?? c.RepId.ToString(System.Globalization.CultureInfo.InvariantCulture)} gives back {Money.Format(c.Amount)} "
            + $"({Money.Percent(c.RatePercent)} of {Money.Format(c.RefundedCredit)})");
        return $"Period {deal.Period} is locked, so the refund is clawed back in {refundPeriod}: {string.Join("; ", parts)}.";
    }
}
