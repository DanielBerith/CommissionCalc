using CommissionCalc.Domain.Common;

namespace CommissionCalc.Domain.Plans;

/// <summary>A commission rate that applies to monthly sales from <see cref="From"/>.</summary>
public sealed record CommissionTier(decimal From, decimal RatePercent);

public static class CommissionTiers
{
    public const int MaxTiers = 10;

    /// <summary>
    /// Checks the tiers of a plan, given in order: the first starts at 0, each later one at a higher amount, and
    /// every rate is a percentage from 0 to 100 that is not lower than the rate below it.
    /// </summary>
    public static IReadOnlyList<CommissionTier> Validate(IEnumerable<CommissionTier> tiers)
    {
        var list = tiers.ToList();
        if (list.Count == 0 || list.Count > MaxTiers)
        {
            throw new BusinessRuleException("invalid_tiers", $"A plan has between 1 and {MaxTiers} tiers.");
        }

        if (list[0].From != 0)
        {
            throw new BusinessRuleException("first_tier_not_zero", "The first tier starts at 0.");
        }

        for (var i = 0; i < list.Count; i++)
        {
            var tier = list[i];
            if (i > 0)
            {
                Money.Amount(tier.From, $"Tier {i + 1}'s start");
                if (tier.From <= list[i - 1].From)
                {
                    throw new BusinessRuleException(
                        "tiers_not_ascending",
                        $"Tier {i + 1} starts at {Money.Format(tier.From)}, which is not above tier {i}'s start of {Money.Format(list[i - 1].From)}.");
                }
            }

            Money.Percentage(tier.RatePercent, $"Tier {i + 1}'s rate", allowZero: true);
            if (i > 0 && tier.RatePercent < list[i - 1].RatePercent)
            {
                throw new BusinessRuleException(
                    "tier_rate_lower",
                    $"Tier {i + 1}'s rate of {Money.Percent(tier.RatePercent)} is lower than tier {i}'s rate of {Money.Percent(list[i - 1].RatePercent)}; higher sales cannot earn a lower rate.");
            }
        }

        return list;
    }

    public static string Describe(IReadOnlyList<CommissionTier> tiers) =>
        string.Join("; ", tiers.Select((t, i) => i + 1 < tiers.Count
            ? $"{Money.Percent(t.RatePercent)} from {Money.Format(t.From)} to {Money.Format(tiers[i + 1].From)}"
            : $"{Money.Percent(t.RatePercent)} from {Money.Format(t.From)}"));
}
