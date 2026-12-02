using CommissionCalc.Domain.Calculation;
using CommissionCalc.Domain.Clawbacks;
using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Deals;
using CommissionCalc.Domain.Plans;
using CommissionCalc.Domain.Reps;
using static CommissionCalc.UnitTests.TestData;

namespace CommissionCalc.UnitTests.Domain;

public class CommissionCalculatorTests
{
    private static readonly CommissionPlan Std = Standard(1);
    private static readonly CommissionPlan Sen = Senior(2);
    private static readonly Dictionary<int, CommissionPlan> Plans = new() { [1] = Std, [2] = Sen };

    private static PeriodCalculation Run(SalesPeriod period, SalesRep[] reps, Deal[] deals, params Clawback[] clawbacks) =>
        CommissionCalculator.Calculate(period, reps, Plans, deals, clawbacks);

    private static Clawback ClawbackFor(SalesRep rep, Deal deal, decimal refund, decimal rate, int id)
    {
        var recorded = deal.RecordRefund(refund, Day(February, 6), null, true, Today, "user1", Now);
        var share = ClawbackCalculator.Calculate(deal, refund, deal.Splits.ToDictionary(s => s.RepId, _ => rate)).Single(s => s.RepId == rep.Id);
        return WithId(new Clawback(deal, recorded, share, Now), id);
    }

    [Fact]
    public void Each_rep_is_paid_on_the_sum_of_their_shares()
    {
        var (ann, ben) = (Rep(1, Std), Rep(2, Sen));
        var deals = new[]
        {
            Deal(1, 18_000m, Day(January, 3), (ann, 100)),
            Deal(2, 30_000m, Day(January, 10), (ann, 60), (ben, 40)),
            Deal(3, 45_000m, Day(January, 15), (ben, 100)),
        };

        var result = Run(January, [ann, ben], deals);

        Assert.Equal([("R-001", 36_000m, 1_400m), ("R-002", 57_000m, 3_420m)], result.Reps.Select(r => (r.Rep.Code, r.Sales, r.Commission)));
        Assert.Equal((93_000m, 4_820m, 0m, 4_820m), (result.TotalSales, result.TotalCommission, result.TotalClawbacks, result.TotalNetPayable));
        Assert.Equal(["D-1", "D-2"], result.Reps[0].Deals.Select(d => d.Reference));
        Assert.Equal(18_000m, result.Reps[0].Deals[1].Credited);
    }

    [Fact]
    public void Only_booked_deals_closed_in_the_month_count()
    {
        var ann = Rep(1, Std);
        var voided = Deal(1, 5_000m, Day(January, 3), (ann, 100));
        voided.Void("user1", null, Now);
        var deals = new[] { voided, Deal(2, 7_000m, Day(February, 1), (ann, 100)), Deal(3, 1_000m, Day(January, 31), (ann, 100)) };

        var rep = Assert.Single(Run(January, [ann], deals).Reps);

        Assert.Equal((1_000m, 30m), (rep.Sales, rep.Commission));
        Assert.Equal("D-3", Assert.Single(rep.Deals).Reference);
    }

    [Fact]
    public void Refunds_before_the_lock_lower_the_sales_credited()
    {
        var (ann, ben) = (Rep(1, Std), Rep(2, Std));
        var deal = Deal(1, 16_000m, Day(January, 8), (ann, 50), (ben, 50));
        deal.RecordRefund(4_000m, Day(January, 20), null, false, Today, "user1", Now);

        var result = Run(January, [ann, ben], [deal]);

        Assert.All(result.Reps, r => Assert.Equal(6_000m, r.Sales));
        Assert.Equal((16_000m, 12_000m), (result.Reps[0].Deals[0].DealAmount, result.Reps[0].Deals[0].CommissionableAmount));
    }

    [Fact]
    public void The_plan_in_force_in_the_month_is_used()
    {
        var rep = Rep(1, Std, January);
        rep.AssignPlan(Sen, February, null, "user1", Now);
        Deal[] deals = [Deal(1, 40_000m, Day(January, 5), (rep, 100)), Deal(2, 40_000m, Day(February, 5), (rep, 100))];

        Assert.Equal(("STD", 1_600m), (Run(January, [rep], deals).Reps[0].Plan!.Code, Run(January, [rep], deals).Reps[0].Commission));
        Assert.Equal(("SENIOR", 2_400m), (Run(February, [rep], deals).Reps[0].Plan!.Code, Run(February, [rep], deals).Reps[0].Commission));
    }

    [Fact]
    public void Active_reps_with_a_plan_get_a_statement_even_without_deals()
    {
        var (idle, noPlan) = (Rep(1, Std), Rep(2));
        var left = Rep(3, Std);
        left.Deactivate();

        var rep = Assert.Single(Run(January, [idle, noPlan, left], []).Reps);

        Assert.Equal((idle, 0m, 0m), (rep.Rep, rep.Sales, rep.Commission));
    }

    [Fact]
    public void A_rep_who_left_still_gets_a_statement_for_deals_and_clawbacks()
    {
        var left = Rep(1, Std);
        var oldDeal = Deal(2, 7_500m, Day(January, 18), (left, 100));
        var clawback = ClawbackFor(left, oldDeal, 7_500m, 3m, 1);
        left.Deactivate();

        var rep = Assert.Single(Run(February, [left], [], clawback).Reps);

        Assert.Equal((0m, 0m, 225m, -225m), (rep.Sales, rep.Commission, rep.ClawbackTotal, rep.NetPayable));
        Assert.Equal(new StatementClawbackLine(1, 2, "D-2", "2026-01", 7_500m, 3m, 225m), Assert.Single(rep.Clawbacks));
    }

    [Fact]
    public void Clawbacks_are_deducted_only_in_their_own_month()
    {
        var ann = Rep(1, Std);
        var clawback = ClawbackFor(ann, Deal(2, 30_000m, Day(January, 10), (ann, 100)), 5_000m, 3.89m, 1);
        var deal = Deal(3, 24_000m, Day(February, 4), (ann, 100));

        var february = Assert.Single(Run(February, [ann], [deal], clawback).Reps);
        var march = Assert.Single(Run(March, [ann], [], clawback).Reps);

        Assert.Equal((800m, 194.50m, 605.50m), (february.Commission, february.ClawbackTotal, february.NetPayable));
        Assert.Equal(0m, march.ClawbackTotal);
    }

    [Fact]
    public void A_rep_with_deals_but_no_plan_stops_the_run()
    {
        var (ann, ben, cat) = (Rep(1), Rep(2, Std), Rep(3));
        Deal[] deals = [Deal(1, 1_000m, Day(January, 3), (ann, 50), (ben, 50)), Deal(2, 2_000m, Day(January, 4), (cat, 100))];

        var exception = Assert.Throws<BusinessRuleException>(() => Run(January, [ann, ben, cat], deals));

        Assert.Equal(("rep_without_plan", "R-001, R-003 have deals in 2026-01 but no commission plan for it; assign a plan first."), (exception.Code, exception.Message));
        Assert.Equal(
            "R-001 has deals in 2026-01 but no commission plan for it; assign a plan first.",
            Assert.Throws<BusinessRuleException>(() => Run(January, [ann, ben], [deals[0]])).Message);
    }

    [Fact]
    public void A_plan_the_caller_did_not_load_is_a_programming_error() =>
        Assert.Throws<InvalidOperationException>(() =>
            CommissionCalculator.Calculate(January, [Rep(1, Standard(5))], Plans, [], []));

    [Fact]
    public void Statements_are_ordered_by_rep_code()
    {
        var reps = new[] { Rep(3, Std), Rep(1, Std), Rep(2, Sen) };

        Assert.Equal(["R-001", "R-002", "R-003"], Run(January, reps, []).Reps.Select(r => r.Rep.Code));
    }

    [Fact]
    public void The_summary_explains_the_figures()
    {
        var ann = Rep(1, Std);
        var clawback = ClawbackFor(ann, Deal(2, 30_000m, Day(January, 10), (ann, 100)), 5_000m, 3.89m, 1);
        Deal[] deals = [Deal(3, 24_000m, Day(February, 4), (ann, 100)), Deal(4, 12_000m, Day(February, 9), (ann, 100))];

        var rep = Run(February, [ann], deals, clawback).Reps[0];

        Assert.Equal(
            "Sales 36,000.00 from 2 deals; plan STD (Marginal): 3% on 20,000.00 + 5% on 16,000.00 = 1,400.00; less clawbacks of 194.50 for D-2; net 1,205.50.",
            rep.Summary);
    }

    [Fact]
    public void The_summary_covers_months_without_sales_or_without_a_plan()
    {
        var idle = Rep(1, Std);
        var left = Rep(2);
        var clawback = ClawbackFor(left, Deal(3, 1_000m, Day(January, 10), (left, 100)), 1_000m, 3m, 1);

        var reps = Run(February, [idle, left], [], clawback).Reps;

        Assert.Equal("Sales 0.00 from 0 deals; plan STD (Marginal): no commission; net 0.00.", reps[0].Summary);
        Assert.Equal("Sales 0.00 from 0 deals; no commission plan this month; less clawbacks of 30.00 for D-3; net -30.00.", reps[1].Summary);
        Assert.Equal("Sales 5,000.00 from 1 deal; plan STD (Marginal): 3% on 5,000.00 = 150.00; net 150.00.", Run(January, [idle], [Deal(4, 5_000m, Day(January, 2), (idle, 100))]).Reps[0].Summary);
    }
}
