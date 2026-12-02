using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Deals;

namespace CommissionCalc.Domain.Clawbacks;

/// <summary>What one rep gives back for a refund: their part of it at the rate they were paid.</summary>
public sealed record ClawbackShare(int RepId, decimal SharePercent, decimal RefundedCredit, decimal RatePercent, decimal Amount);

/// <summary>
/// Works out the clawbacks for a refund on a deal whose month is locked. The refund is divided between the reps
/// in the deal's split, and each part is clawed back at the effective rate on that rep's locked statement.
/// A rep whose part comes to less than a cent gives nothing back.
/// </summary>
public static class ClawbackCalculator
{
    public static IReadOnlyList<ClawbackShare> Calculate(Deal deal, decimal refundAmount, IReadOnlyDictionary<int, decimal> effectiveRates)
    {
        var parts = DealSplits.Divide(refundAmount, deal.Splits.Select(s => s.SharePercent).ToList());
        var shares = new List<ClawbackShare>();
        for (var i = 0; i < deal.Splits.Count; i++)
        {
            var split = deal.Splits[i];
            if (!effectiveRates.TryGetValue(split.RepId, out var rate))
            {
                throw new InvalidOperationException($"Rep {split.RepId} has no statement for {deal.Period}, where deal {deal.Reference} was paid.");
            }

            var amount = Money.Round(parts[i] * rate / 100);
            if (amount > 0)
            {
                shares.Add(new ClawbackShare(split.RepId, split.SharePercent, parts[i], rate, amount));
            }
        }

        return shares;
    }
}
