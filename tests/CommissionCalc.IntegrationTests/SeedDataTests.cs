using CommissionCalc.Application.Clawbacks;
using CommissionCalc.Application.Deals;
using CommissionCalc.Application.Periods;
using CommissionCalc.Application.Plans;
using CommissionCalc.Application.Reps;
using CommissionCalc.Application.Statements;
using CommissionCalc.Domain.Deals;
using CommissionCalc.Domain.Periods;
using CommissionCalc.Domain.Plans;
using CommissionCalc.Domain.Statements;
using CommissionCalc.IntegrationTests.Infrastructure;
using static CommissionCalc.IntegrationTests.Infrastructure.TestApi;

namespace CommissionCalc.IntegrationTests;

/// <summary>The seed data, built relative to the test clock: M is March 2026, so M-3 is December 2025.</summary>
public class SeedDataTests(SeededApiFactory factory) : IClassFixture<SeededApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task Two_months_are_locked_one_needs_another_run_and_the_current_one_is_open()
    {
        var periods = await _api.ListAsync<PeriodDto>("/api/periods");

        Assert.Equal(
            [("2026-03", PeriodStatus.Open, false, 0), ("2026-02", PeriodStatus.Calculated, true, 1), ("2026-01", PeriodStatus.Locked, false, 2), ("2025-12", PeriodStatus.Locked, false, 1)],
            periods.Items.Select(p => (p.Period, p.Status, p.NeedsRerun, p.RunCount)));
        Assert.Equal([0m, 2_850m, 9_185m, 6_140m], periods.Items.Select(p => p.TotalCommission));
        Assert.Equal([1, 2, 0, 0], periods.Items.Select(p => p.ClawbackCount));
    }

    [Fact]
    public async Task The_first_locked_month_pays_each_plan_as_set_up()
    {
        var statements = await _api.ListAsync<StatementSummaryDto>("/api/statements?period=2025-12");

        Assert.Equal(
            [("R-001", "STD", 36_000m, 1_400m), ("R-002", "SENIOR", 57_000m, 3_420m), ("R-003", "STD", 22_000m, 700m), ("R-004", "LEGACY", 12_000m, 350m), ("R-005", "STD", 9_000m, 270m)],
            statements.Items.Select(s => (s.RepCode, s.PlanCode, s.Sales, s.Commission)));
        Assert.All(statements.Items, s => Assert.Equal(StatementStatus.Final, s.Status));
    }

    [Fact]
    public async Task A_refund_before_the_lock_lowered_the_deal_in_its_own_month()
    {
        var deal = Assert.Single((await _api.ListAsync<DealDto>("/api/deals?search=D-1008")).Items);
        var r003 = (await _api.ListAsync<StatementSummaryDto>("/api/statements?period=2026-01")).Items.Single(s => s.RepCode == "R-003");

        Assert.Equal((16_000m, 12_000m, false), (deal.Amount, deal.CommissionableAmount, deal.Refunds[0].CreatesClawback));
        Assert.Equal((9_000m, 270m, 2), (r003.Sales, r003.Commission, r003.RunNumber));
    }

    [Fact]
    public async Task Refunds_after_the_lock_created_clawbacks_in_later_months()
    {
        var clawbacks = await _api.ListAsync<ClawbackDto>("/api/clawbacks");

        Assert.Equal(
            [("D-1010", "R-005", "2026-03", "2026-01", 225m), ("D-1002", "R-001", "2026-02", "2025-12", 116.70m), ("D-1002", "R-002", "2026-02", "2025-12", 120m)],
            clawbacks.Items.Select(c => (c.DealReference, c.RepCode, c.Period, c.OriginalPeriod, c.Amount)));
    }

    [Fact]
    public async Task The_month_needing_a_rerun_shows_its_clawbacks_but_not_the_late_deal()
    {
        var statements = (await _api.ListAsync<StatementSummaryDto>("/api/statements?period=2026-02")).Items;
        var r001 = statements.Single(s => s.RepCode == "R-001");

        Assert.Equal((24_000m, 800m, 116.70m, 683.30m), (r001.Sales, r001.Commission, r001.ClawbackTotal, r001.NetPayable));
        Assert.Equal(("STD", 650m), (statements.Single(s => s.RepCode == "R-004").PlanCode, statements.Single(s => s.RepCode == "R-004").Commission));
        Assert.Single(await LateDealsAsync());
    }

    [Fact]
    public async Task Plans_cover_both_methods_a_retired_plan_and_a_draft()
    {
        var plans = (await _api.ListAsync<PlanDto>("/api/plans")).Items;

        Assert.Equal(
            [("SENIOR", PlanStatus.Active, TierMethod.Retroactive), ("STD", PlanStatus.Active, TierMethod.Marginal), ("STD-NEXT", PlanStatus.Draft, TierMethod.Marginal), ("LEGACY", PlanStatus.Retired, TierMethod.Marginal)],
            plans.Select(p => (p.Code, p.Status, p.Method)));
        Assert.Equal([2, 3, 0, 0], plans.Select(p => p.RepsOnPlan));
    }

    [Fact]
    public async Task Reps_cover_a_promotion_a_plan_change_a_leaver_and_a_rep_without_a_plan()
    {
        var reps = (await _api.ListAsync<RepDto>("/api/reps")).Items.ToDictionary(r => r.Code);

        Assert.Equal(["STD", "SENIOR"], reps["R-003"].Assignments.Select(a => a.PlanCode));
        Assert.Equal(["LEGACY", "STD"], reps["R-004"].Assignments.Select(a => a.PlanCode));
        Assert.False(reps["R-005"].IsActive);
        Assert.Null(reps["R-006"].CurrentPlanCode);
    }

    [Fact]
    public async Task Deals_include_splits_a_void_and_both_kinds_of_refund()
    {
        var deals = (await _api.ListAsync<DealDto>("/api/deals?pageSize=50")).Items;

        Assert.Equal(18, deals.Count);
        Assert.Equal("D-1015", Assert.Single(deals, d => d.Status == DealStatus.Voided).Reference);
        Assert.Equal(5, deals.Count(d => d.Splits.Count == 2));
        Assert.Equal(["D-1002", "D-1008", "D-1010"], deals.Where(d => d.Refunds.Count > 0).Select(d => d.Reference).Order());
        Assert.Equal(2, deals.Count(d => d.Period == "2026-03"));
    }

    private async Task<IReadOnlyList<DealDto>> LateDealsAsync()
    {
        var february = (await _api.ListAsync<DealDto>("/api/deals?period=2026-02&status=Booked")).Items;
        var statements = (await _api.ListAsync<StatementSummaryDto>("/api/statements?period=2026-02")).Items;
        var r001Deals = await _api.Client.GetOkAsync<StatementDto>($"/api/statements/{statements.Single(s => s.RepCode == "R-001").Id}");
        return february.Where(d => d.Splits.Any(s => s.RepCode == "R-001") && r001Deals.Deals.All(l => l.DealId != d.Id)).ToList();
    }
}

public class SeedWorkflowTests : IsolatedApiTests<SeededApiFactory>
{
    [Fact]
    public async Task Running_and_locking_the_month_that_needs_it_takes_in_the_late_deal()
    {
        var run = await Api.RunAsync(February);
        var locked = await Api.LockAsync(February);

        var r001 = run.Statements.Single(s => s.RepCode == "R-001");
        Assert.Equal((30_500m, 1_125m, 1_008.30m), (r001.Sales, r001.Commission, r001.NetPayable));
        Assert.Equal(1, run.StatementsRemoved);
        Assert.Equal(PeriodStatus.Locked, locked.Status);
    }

    [Fact]
    public async Task The_current_month_charges_the_clawback_to_the_rep_who_left()
    {
        var run = await Api.RunAsync(March);

        var leaver = run.Statements.Single(s => s.RepCode == "R-005");
        Assert.Equal((0m, 225m, -225m), (leaver.Commission, leaver.ClawbackTotal, leaver.NetPayable));
        Assert.Equal("SENIOR", run.Statements.Single(s => s.RepCode == "R-003").PlanCode);
        Assert.DoesNotContain(run.Statements, s => s.RepCode == "R-006");
    }
}
