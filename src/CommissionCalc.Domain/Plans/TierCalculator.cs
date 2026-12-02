using CommissionCalc.Domain.Common;

namespace CommissionCalc.Domain.Plans;

/// <summary>How much of the sales fell in a tier and what it earned. <see cref="To"/> is empty for the top tier.</summary>
public sealed record TierLine(decimal From, decimal? To, decimal RatePercent, decimal Amount, decimal Commission);

public sealed record TierResult(decimal Sales, decimal Commission, IReadOnlyList<TierLine> Lines)
{
    /// <summary>The commission as a percentage of the sales, to two decimals; 0 without sales.</summary>
    public decimal EffectiveRate => Sales == 0 ? 0 : Math.Round(Commission / Sales * 100, 2, MidpointRounding.AwayFromZero);
}

/// <summary>Works out the commission on a month's sales from a plan's tiers.</summary>
public static class TierCalculator
{
    public static TierResult Calculate(decimal sales, TierMethod method, IReadOnlyList<CommissionTier> tiers)
    {
        if (sales < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sales), "Sales cannot be negative.");
        }

        var lines = method == TierMethod.Marginal ? Marginal(sales, tiers) : Retroactive(sales, tiers);
        return new TierResult(sales, lines.Sum(l => l.Commission), lines);
    }

    private static List<TierLine> Marginal(decimal sales, IReadOnlyList<CommissionTier> tiers)
    {
        var lines = new List<TierLine>();
        for (var i = 0; i < tiers.Count; i++)
        {
            var tier = tiers[i];
            decimal? to = i + 1 < tiers.Count ? tiers[i + 1].From : null;
            var amount = Math.Max(0, Math.Min(sales, to ?? sales) - tier.From);
            lines.Add(new TierLine(tier.From, to, tier.RatePercent, amount, Money.Round(amount * tier.RatePercent / 100)));
        }

        return lines;
    }

    private static List<TierLine> Retroactive(decimal sales, IReadOnlyList<CommissionTier> tiers)
    {
        var reached = tiers.Count(t => t.From <= sales) - 1;
        var lines = new List<TierLine>();
        for (var i = 0; i < tiers.Count; i++)
        {
            var tier = tiers[i];
            decimal? to = i + 1 < tiers.Count ? tiers[i + 1].From : null;
            var amount = i == reached && sales > 0 ? sales : 0;
            lines.Add(new TierLine(tier.From, to, tier.RatePercent, amount, Money.Round(amount * tier.RatePercent / 100)));
        }

        return lines;
    }
}
