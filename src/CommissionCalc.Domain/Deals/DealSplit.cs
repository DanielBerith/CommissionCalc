using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Reps;

namespace CommissionCalc.Domain.Deals;

/// <summary>A rep's share of a deal, as a percentage of its amount.</summary>
public sealed record SplitShare(int RepId, decimal SharePercent);

public sealed class DealSplit
{
    private DealSplit()
    {
    }

    internal DealSplit(int repId, decimal sharePercent)
    {
        RepId = repId;
        SharePercent = sharePercent;
    }

    public int RepId { get; private set; }

    public decimal SharePercent { get; private set; }
}

public static class DealSplits
{
    public const int MaxReps = 5;

    /// <summary>
    /// Checks how a deal is split: between 1 and 5 reps, each named once with a share above 0, the shares adding
    /// up to exactly 100%. New reps on a deal must be active; reps already credited with it may have left since.
    /// </summary>
    public static IReadOnlyList<SplitShare> Validate(
        IReadOnlyList<SplitShare> shares,
        IReadOnlyDictionary<int, SalesRep> reps,
        IReadOnlySet<int>? alreadyCredited = null)
    {
        if (shares.Count == 0 || shares.Count > MaxReps)
        {
            throw new BusinessRuleException("invalid_split", $"A deal is split between 1 and {MaxReps} reps.");
        }

        if (shares.GroupBy(s => s.RepId).FirstOrDefault(g => g.Count() > 1) is { } repeated)
        {
            throw new BusinessRuleException("duplicate_split_rep", $"Rep {Code(repeated.Key, reps)} is named more than once in the split.");
        }

        foreach (var share in shares)
        {
            if (!reps.TryGetValue(share.RepId, out var rep))
            {
                throw new NotFoundException(SalesRep.EntityName, share.RepId);
            }

            if (!rep.IsActive && alreadyCredited?.Contains(rep.Id) != true)
            {
                throw new BusinessRuleException("rep_inactive", $"Sales rep {rep.Code} is inactive and cannot be credited with new deals.");
            }

            Money.Percentage(share.SharePercent, $"{rep.Code}'s share", allowZero: false);
        }

        var total = shares.Sum(s => s.SharePercent);
        if (total != 100)
        {
            throw new BusinessRuleException("split_not_100", $"The shares add up to {Money.Percent(total)}; they must add up to 100%.");
        }

        return shares;
    }

    /// <summary>
    /// Divides an amount between the shares in cents. Each share is rounded, and the last takes what rounding left
    /// over, so the parts always add up to the amount.
    /// </summary>
    public static IReadOnlyList<decimal> Divide(decimal amount, IReadOnlyList<decimal> sharePercents)
    {
        var parts = new List<decimal>();
        for (var i = 0; i < sharePercents.Count; i++)
        {
            parts.Add(i == sharePercents.Count - 1
                ? amount - parts.Sum()
                : Money.Round(amount * sharePercents[i] / 100));
        }

        return parts;
    }

    private static string Code(int repId, IReadOnlyDictionary<int, SalesRep> reps) =>
        reps.TryGetValue(repId, out var rep) ? rep.Code : repId.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
