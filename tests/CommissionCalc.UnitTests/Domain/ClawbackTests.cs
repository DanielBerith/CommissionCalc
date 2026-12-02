using CommissionCalc.Domain.Clawbacks;
using static CommissionCalc.UnitTests.TestData;

namespace CommissionCalc.UnitTests.Domain;

public class ClawbackTests
{
    private static readonly CommissionCalc.Domain.Reps.SalesRep Ann = Rep(1);
    private static readonly CommissionCalc.Domain.Reps.SalesRep Ben = Rep(2);

    [Fact]
    public void Each_rep_gives_back_their_part_of_the_refund_at_their_effective_rate()
    {
        var deal = Deal(2, 30_000m, Day(January, 10), (Ann, 60), (Ben, 40));

        var shares = ClawbackCalculator.Calculate(deal, 5_000m, new Dictionary<int, decimal> { [1] = 3.89m, [2] = 6m });

        Assert.Equal(
            [new ClawbackShare(1, 60, 3_000m, 3.89m, 116.70m), new ClawbackShare(2, 40, 2_000m, 6m, 120.00m)],
            shares);
    }

    [Fact]
    public void A_rep_who_earned_nothing_gives_nothing_back()
    {
        var deal = Deal(2, 4_000m, Day(January, 10), (Ann, 50), (Ben, 50));

        var shares = ClawbackCalculator.Calculate(deal, 4_000m, new Dictionary<int, decimal> { [1] = 0m, [2] = 5m });

        Assert.Equal(2, Assert.Single(shares).RepId);
    }

    [Fact]
    public void Parts_smaller_than_a_cent_are_dropped() =>
        Assert.Empty(ClawbackCalculator.Calculate(Deal(2, 100m, Day(January, 10), (Ann, 100)), 0.10m, new Dictionary<int, decimal> { [1] = 3m }));

    [Fact]
    public void A_rep_without_a_statement_in_the_deals_month_is_a_programming_error() =>
        Assert.Throws<InvalidOperationException>(() =>
            ClawbackCalculator.Calculate(Deal(2, 100m, Day(January, 10), (Ann, 100)), 50m, new Dictionary<int, decimal>()));

    [Fact]
    public void A_clawback_falls_in_the_month_of_the_refund_and_raises_clawback_created()
    {
        var deal = Deal(2, 30_000m, Day(January, 10), (Ann, 60), (Ben, 40));
        var refund = deal.RecordRefund(5_000m, Day(March, 6), "Returned", true, Today, "user1", Now);

        var clawback = WithId(new Clawback(deal, refund, new ClawbackShare(1, 60, 3_000m, 3.89m, 116.70m), Now), 9);

        Assert.Equal((March, January, "D-2", 116.70m), (clawback.Period, clawback.OriginalPeriod, clawback.DealReference, clawback.Amount));
        Assert.Equal(new ClawbackCreated(9, 2, 1, "2026-03", "2026-01", 116.70m, Now), Assert.Single(clawback.DequeueDomainEvents()));
    }

    [Fact]
    public void A_clawback_cannot_fall_in_the_deals_own_month()
    {
        var deal = Deal(2, 1_000m, Day(March, 2), (Ann, 100));
        var refund = deal.RecordRefund(500m, Day(March, 6), null, true, Today, "user1", Now);

        Assert.Throws<ArgumentException>(() => new Clawback(deal, refund, new ClawbackShare(1, 100, 500m, 3m, 15m), Now));
    }
}
