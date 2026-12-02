using System.Net;
using CommissionCalc.Application.Deals;
using CommissionCalc.Application.Periods;
using CommissionCalc.Application.Statements;
using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Periods;
using CommissionCalc.Domain.Plans;
using CommissionCalc.Domain.Statements;
using CommissionCalc.IntegrationTests.Infrastructure;
using static CommissionCalc.IntegrationTests.Infrastructure.TestApi;

namespace CommissionCalc.IntegrationTests;

public class PeriodApiTests : IsolatedApiTests<ApiFactory>
{
    private async Task<(int Plan, int Ann, int Ben)> TeamAsync()
    {
        var plan = await Api.ActivePlanAsync();
        return (plan.Id, (await Api.CreateRepAsync(plan.Id)).Id, (await Api.CreateRepAsync(plan.Id)).Id);
    }

    [Fact]
    public async Task A_run_makes_a_draft_statement_per_rep()
    {
        var (_, ann, ben) = await TeamAsync();
        await Api.CreateDealAsync(Day(February, 3), 18_000m, (ann, 100));
        await Api.CreateDealAsync(Day(February, 10), 30_000m, (ann, 60), (ben, 40));

        var run = await Api.RunAsync(February);

        Assert.Equal((PeriodStatus.Calculated, 1, false, 2, 1_760m), (run.Period.Status, run.Period.RunCount, run.Period.NeedsRerun, run.Period.StatementCount, run.Period.TotalCommission));
        Assert.Equal((2, 0, 0), (run.StatementsCreated, run.StatementsRecalculated, run.StatementsRemoved));
        Assert.Equal([(ann, 36_000m, 1_400m), (ben, 12_000m, 360m)], run.Statements.OrderBy(s => s.RepId).Select(s => (s.RepId, s.Sales, s.Commission)));
        Assert.All(run.Statements, s => Assert.Equal(StatementStatus.Draft, s.Status));
        Assert.Equal((2, 48_000m), (run.Period.DealCount, run.Period.DealAmount));
    }

    [Fact]
    public async Task A_run_raises_period_calculated()
    {
        var (_, ann, _) = await TeamAsync();
        await Api.CreateDealAsync(Day(February, 3), 10_000m, (ann, 100));

        await Api.As("user2").RunAsync(February);

        var calculated = Assert.Single(Factory.Events.Received<PeriodCalculated>());
        Assert.Equal(("2026-02", 1, 2, 300m, "user2"), (calculated.Period, calculated.RunNumber, calculated.StatementCount, calculated.TotalCommission, calculated.CalculatedBy));
    }

    [Fact]
    public async Task A_rerun_replaces_the_figures_of_each_statement()
    {
        var (_, ann, ben) = await TeamAsync();
        await Api.CreateDealAsync(Day(February, 3), 10_000m, (ann, 100));
        await Api.RunAsync(February);
        await Api.CreateDealAsync(Day(February, 4), 15_000m, (ann, 100));
        await Api.Client.PostAsync($"/api/reps/{ben}/deactivate", null);

        var rerun = await Api.RunAsync(February);

        Assert.Equal((2, 0, 1, 1), (rerun.Period.RunCount, rerun.StatementsCreated, rerun.StatementsRecalculated, rerun.StatementsRemoved));
        var statement = Assert.Single(rerun.Statements);
        Assert.Equal((ann, 25_000m, 850m, 2), (statement.RepId, statement.Sales, statement.Commission, statement.RunNumber));
        Assert.Empty((await Api.ListAsync<StatementSummaryDto>($"/api/statements?repId={ben}")).Items);
    }

    [Fact]
    public async Task A_change_after_a_run_must_be_run_again_before_locking()
    {
        var (_, ann, _) = await TeamAsync();
        await Api.CloseAsync(January);
        await Api.RunAsync(February);
        await Api.CreateDealAsync(Day(February, 20), 5_000m, (ann, 100));

        var period = await Api.PeriodAsync(February);
        var locking = await Api.PostLockAsync(February);

        Assert.True(period.NeedsRerun);
        Assert.Equal("period_needs_rerun", (await locking.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        await Api.RunAsync(February);
        Assert.Equal(PeriodStatus.Locked, (await Api.LockAsync(February)).Status);
    }

    [Fact]
    public async Task Locking_makes_the_statements_final_and_raises_period_locked()
    {
        var (_, ann, _) = await TeamAsync();
        await Api.CreateDealAsync(Day(February, 3), 10_000m, (ann, 100));
        await Api.RunAsync(February);

        var locked = await Api.As("user3").LockAsync(February);

        Assert.Equal((PeriodStatus.Locked, "user3"), (locked.Status, locked.LockedBy));
        Assert.Empty(locked.AllowedTransitions);
        var statement = await Api.StatementAsync(February, ann);
        Assert.Equal(StatementStatus.Final, statement.Status);
        Assert.NotNull(statement.FinalizedAt);
        var lockedEvent = Assert.Single(Factory.Events.Received<PeriodLocked>());
        Assert.Equal(("2026-02", 300m, "user3"), (lockedEvent.Period, lockedEvent.TotalCommission, lockedEvent.LockedBy));
    }

    [Fact]
    public async Task Months_are_locked_in_order()
    {
        var (_, ann, _) = await TeamAsync();
        await Api.CreateDealAsync(Day(January, 3), 1_000m, (ann, 100));
        await Api.RunAsync(January);
        await Api.RunAsync(February);

        var outOfOrder = await Api.PostLockAsync(February);

        var problem = await outOfOrder.ProblemAsync(HttpStatusCode.UnprocessableEntity);
        Assert.Equal(("earlier_period_unlocked", "Period 2026-01 has commission activity and must be locked before 2026-02."), (problem.Code(), problem.GetProperty("detail").GetString()));
        await Api.LockAsync(January);
        await Api.LockAsync(February);
    }

    [Fact]
    public async Task A_month_is_locked_only_after_it_ends()
    {
        await TeamAsync();
        await Api.RunAsync(March);

        var early = await Api.PostLockAsync(March);
        Factory.Time.SetUtcNow(new DateTimeOffset(2026, 4, 1, 8, 0, 0, TimeSpan.Zero));
        var afterwards = await Api.LockAsync(March);

        Assert.Equal("period_not_ended", (await early.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal(PeriodStatus.Locked, afterwards.Status);
    }

    [Fact]
    public async Task A_month_that_was_not_run_cannot_be_locked()
    {
        var (_, ann, _) = await TeamAsync();
        await Api.CreateDealAsync(Day(February, 3), 1_000m, (ann, 100));

        var open = await Api.PostLockAsync(February);
        var unknown = await Api.PostLockAsync(January);

        Assert.Equal("invalid_status_transition", (await open.ProblemAsync(HttpStatusCode.Conflict)).Code());
        await unknown.ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_locked_month_cannot_be_run_again()
    {
        await TeamAsync();
        await Api.CloseAsync(February);

        var response = await Api.PostRunAsync(February);

        var problem = await response.ProblemAsync(HttpStatusCode.Conflict);
        Assert.Equal("Commission period cannot move from Locked to Calculated.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Future_months_cannot_be_run_and_months_are_written_yyyy_MM()
    {
        var future = await Api.PostRunAsync(new SalesPeriod(2026, 4));
        var badMonth = await Api.Client.PostAsync("/api/periods/2026-4/run", null);

        Assert.Equal("period_not_started", (await future.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal(["Must be a month in the form yyyy-MM."], (await badMonth.ProblemAsync(HttpStatusCode.BadRequest)).FieldErrors("period"));
        await (await Api.Client.GetAsync("/api/periods/2026-02")).ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_locked_month_takes_no_new_deals_changes_or_voids()
    {
        var (_, ann, _) = await TeamAsync();
        var february = await Api.CreateDealAsync(Day(February, 3), 1_000m, (ann, 100));
        var march = await Api.CreateDealAsync(Day(March, 3), 1_000m, (ann, 100));
        await Api.CloseAsync(February);

        var booking = await Api.PostDealAsync(Day(February, 9), 1_000m, (ann, 100));
        var earlier = await Api.PostDealAsync(Day(January, 9), 1_000m, (ann, 100));
        var moving = await Api.Client.PutJsonAsync($"/api/deals/{march.Id}", new UpdateDealRequest("Deal", 1_000m, Day(February, 9), [new SplitRequest(ann, 100)]));
        var voiding = await Api.Client.PostAsync($"/api/deals/{february.Id}/void", null);

        Assert.Equal("Period 2026-02 is locked; deals, refunds and plans in it can no longer change.", (await booking.ProblemAsync(HttpStatusCode.UnprocessableEntity)).GetProperty("detail").GetString());
        Assert.Equal("period_locked", (await earlier.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("period_locked", (await moving.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("period_locked", (await voiding.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task A_plan_change_cannot_reach_back_into_a_locked_month()
    {
        var (_, ann, _) = await TeamAsync();
        var senior = await Api.ActivePlanAsync(TierMethod.Retroactive, (0, 4), (30_000, 6));
        await Api.CloseAsync(February);

        var response = await Api.PostAssignAsync(ann, senior.Id, February);

        Assert.Equal("assignment_in_locked_period", (await response.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal(senior.Code, (await Api.AssignAsync(ann, senior.Id, March)).Assignments[^1].PlanCode);
    }

    [Fact]
    public async Task A_plan_change_marks_calculated_months_from_then_on_for_another_run()
    {
        var (_, ann, _) = await TeamAsync();
        var senior = await Api.ActivePlanAsync(TierMethod.Retroactive, (0, 4), (30_000, 6));
        await Api.CreateDealAsync(Day(February, 3), 10_000m, (ann, 100));
        await Api.RunAsync(January);
        await Api.RunAsync(February);

        await Api.AssignAsync(ann, senior.Id, February);
        var rerun = await Api.RunAsync(February);

        Assert.False((await Api.PeriodAsync(January)).NeedsRerun);
        var statement = rerun.Statements.Single(s => s.RepId == ann);
        Assert.Equal((senior.Code, 400m), (statement.PlanCode, statement.Commission));
    }

    [Fact]
    public async Task A_rep_with_deals_but_no_plan_stops_the_run()
    {
        var rep = await Api.CreateRepAsync();
        await Api.CreateDealAsync(Day(February, 3), 1_000m, (rep.Id, 100));

        var response = await Api.PostRunAsync(February);

        var problem = await response.ProblemAsync(HttpStatusCode.UnprocessableEntity);
        Assert.Equal(("rep_without_plan", $"{rep.Code} has deals in 2026-02 but no commission plan for it; assign a plan first."), (problem.Code(), problem.GetProperty("detail").GetString()));
        Assert.Equal((PeriodStatus.Open, 0), ((await Api.PeriodAsync(February)).Status, (await Api.PeriodAsync(February)).RunCount));
    }

    [Fact]
    public async Task A_retired_plan_keeps_paying_the_reps_still_on_it()
    {
        var (plan, ann, _) = await TeamAsync();
        await Api.Client.PostAsync($"/api/plans/{plan}/retire", null);
        await Api.CreateDealAsync(Day(March, 3), 30_000m, (ann, 100));

        var run = await Api.RunAsync(March);

        Assert.Equal(1_100m, run.Statements.Single(s => s.RepId == ann).Commission);
    }

    [Fact]
    public async Task Periods_are_listed_newest_first_and_filtered()
    {
        await TeamAsync();
        await Api.CloseAsync(December);
        await Api.CloseAsync(January);
        await Api.RunAsync(February);

        var all = await Api.ListAsync<PeriodDto>("/api/periods");
        var locked = await Api.ListAsync<PeriodDto>("/api/periods?status=Locked");
        var of2025 = await Api.ListAsync<PeriodDto>("/api/periods?year=2025");
        var current = await Api.ListAsync<PeriodDto>("/api/periods?needsRerun=false&status=Calculated");

        Assert.Equal(["2026-02", "2026-01", "2025-12"], all.Items.Select(p => p.Period));
        Assert.Equal(["2026-01", "2025-12"], locked.Items.Select(p => p.Period));
        Assert.Equal("2025-12", Assert.Single(of2025.Items).Period);
        Assert.Equal("2026-02", Assert.Single(current.Items).Period);
    }

    [Fact]
    public async Task Statements_are_filtered_by_month_rep_status_and_plan()
    {
        var (plan, ann, ben) = await TeamAsync();
        await Api.CreateDealAsync(Day(January, 3), 1_000m, (ann, 100));
        await Api.CloseAsync(January);
        await Api.RunAsync(February);

        Assert.Equal(4, (await Api.ListAsync<StatementSummaryDto>("/api/statements")).TotalCount);
        Assert.Equal(2, (await Api.ListAsync<StatementSummaryDto>("/api/statements?period=2026-01&status=Final")).TotalCount);
        Assert.Equal(["2026-02"], (await Api.ListAsync<StatementSummaryDto>($"/api/statements?repId={ben}&status=Draft")).Items.Select(s => s.Period));
        Assert.Equal(4, (await Api.ListAsync<StatementSummaryDto>($"/api/statements?planId={plan}")).TotalCount);
        Assert.Empty((await Api.ListAsync<StatementSummaryDto>("/api/statements?hasClawbacks=true")).Items);
    }

    [Fact]
    public async Task A_statement_shows_its_deals_tiers_and_summary()
    {
        var (_, ann, ben) = await TeamAsync();
        var deal = await Api.CreateDealAsync(Day(February, 10), 30_000m, (ann, 60), (ben, 40));
        await Api.CreateDealAsync(Day(February, 3), 18_000m, (ann, 100));
        await Api.RunAsync(February);

        var statement = await Api.StatementAsync(February, ann);

        Assert.Equal((36_000m, 1_400m, 3.89m, 1_400m), (statement.Sales, statement.Commission, statement.EffectiveRate, statement.NetPayable));
        Assert.Equal([18_000m, 18_000m], statement.Deals.Select(d => d.Credited));
        Assert.Equal((deal.Reference, 60m, 30_000m), (statement.Deals[1].Reference, statement.Deals[1].SharePercent, statement.Deals[1].DealAmount));
        Assert.Equal([20_000m, 16_000m, 0m], statement.Tiers.Select(t => t.Amount));
        Assert.Equal("Sales 36,000.00 from 2 deals; plan " + statement.PlanCode + " (Marginal): 3% on 20,000.00 + 5% on 16,000.00 = 1,400.00; net 1,400.00.", statement.Summary);
        await (await Api.Client.GetAsync("/api/statements/99999")).ProblemAsync(HttpStatusCode.NotFound);
    }
}
