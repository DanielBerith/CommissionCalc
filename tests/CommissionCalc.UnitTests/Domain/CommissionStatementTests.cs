using CommissionCalc.Domain.Calculation;
using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Plans;
using CommissionCalc.Domain.Statements;
using static CommissionCalc.UnitTests.TestData;

namespace CommissionCalc.UnitTests.Domain;

public class CommissionStatementTests
{
    private static readonly CommissionPlan Std = Standard(1);

    private static RepCalculation Calculate(CommissionCalc.Domain.Reps.SalesRep rep, params decimal[] amounts) =>
        CommissionCalculator.Calculate(
            January,
            [rep],
            new Dictionary<int, CommissionPlan> { [1] = Std },
            amounts.Select((a, i) => Deal(i + 1, a, Day(January, i + 1), (rep, 100))).ToList(),
            []).Reps.Single();

    [Fact]
    public void A_statement_copies_the_figures_of_its_calculation()
    {
        var rep = Rep(1, Std);

        var statement = new CommissionStatement(Calculate(rep, 18_000m, 18_000m), January, 1, Now);

        Assert.Equal((January, 1, "R-001", "Sales Rep 001", 1, "STD", TierMethod.Marginal), (statement.Period, statement.RepId, statement.RepCode, statement.RepName, statement.PlanId, statement.PlanCode, statement.Method));
        Assert.Equal((36_000m, 1_400m, 3.89m, 0m, 1_400m), (statement.Sales, statement.Commission, statement.EffectiveRate, statement.ClawbackTotal, statement.NetPayable));
        Assert.Equal((2, 3, 0), (statement.Deals.Count, statement.Tiers.Count, statement.Clawbacks.Count));
        Assert.Equal((StatementStatus.Draft, 1, Now), (statement.Status, statement.RunNumber, statement.CalculatedAt));
        Assert.StartsWith("Sales 36,000.00 from 2 deals", statement.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void A_draft_is_replaced_by_the_next_run()
    {
        var rep = Rep(1, Std);
        var statement = new CommissionStatement(Calculate(rep, 18_000m), January, 1, Now);

        statement.Recalculate(Calculate(rep, 18_000m, 6_500m), 2, Now.AddHours(2));

        Assert.Equal((24_500m, 825m, 2, Now.AddHours(2)), (statement.Sales, statement.Commission, statement.RunNumber, statement.CalculatedAt));
    }

    [Fact]
    public void A_statement_only_takes_its_own_reps_figures()
    {
        var statement = new CommissionStatement(Calculate(Rep(1, Std), 1_000m), January, 1, Now);

        Assert.Throws<ArgumentException>(() => statement.Recalculate(Calculate(Rep(2, Std), 1_000m), 2, Now));
    }

    [Fact]
    public void A_final_statement_cannot_change()
    {
        var rep = Rep(1, Std);
        var statement = new CommissionStatement(Calculate(rep, 1_000m), January, 1, Now);

        statement.Finalize(Now.AddDays(3));

        Assert.Equal((StatementStatus.Final, Now.AddDays(3)), (statement.Status, statement.FinalizedAt));
        var exception = Assert.Throws<BusinessRuleException>(() => statement.Recalculate(Calculate(rep, 2_000m), 2, Now));
        Assert.Equal(("statement_final", "The 2026-01 statement of R-001 is final."), (exception.Code, exception.Message));
        Assert.Throws<InvalidStatusTransitionException>(() => statement.Finalize(Now));
    }

    [Fact]
    public void A_statement_without_a_plan_has_no_plan_or_tiers()
    {
        var rep = Rep(1);
        var calculation = new RepCalculation(rep, null, [], new TierResult(0, 0, []), []);

        var statement = new CommissionStatement(calculation, January, 1, Now);

        Assert.Equal((null, null, null, 0), (statement.PlanId, statement.PlanCode, statement.Method, statement.Tiers.Count));
    }
}
