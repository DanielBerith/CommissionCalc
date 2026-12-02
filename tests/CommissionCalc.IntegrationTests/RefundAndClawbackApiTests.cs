using System.Net;
using CommissionCalc.Application.Clawbacks;
using CommissionCalc.Domain.Clawbacks;
using CommissionCalc.Domain.Plans;
using CommissionCalc.IntegrationTests.Infrastructure;
using static CommissionCalc.IntegrationTests.Infrastructure.TestApi;

namespace CommissionCalc.IntegrationTests;

public class RefundAndClawbackApiTests : IsolatedApiTests<ApiFactory>
{
    /// <summary>
    /// Ann is on a marginal plan and Ben on a retroactive one. In January Ann sells 36,000 (an effective 3.89%)
    /// and Ben 57,000 (6%), including a 30,000 deal they share 60/40. January is then locked.
    /// </summary>
    private async Task<(int Ann, int Ben, int SharedDeal)> LockedJanuaryAsync()
    {
        var standard = await Api.ActivePlanAsync();
        var senior = await Api.ActivePlanAsync(TierMethod.Retroactive, (0, 4), (30_000, 6), (60_000, 9));
        var (ann, ben) = ((await Api.CreateRepAsync(standard.Id)).Id, (await Api.CreateRepAsync(senior.Id)).Id);
        await Api.CreateDealAsync(Day(January, 3), 18_000m, (ann, 100));
        var shared = await Api.CreateDealAsync(Day(January, 10), 30_000m, (ann, 60), (ben, 40));
        await Api.CreateDealAsync(Day(January, 15), 45_000m, (ben, 100));
        await Api.CloseAsync(January);
        return (ann, ben, shared.Id);
    }

    [Fact]
    public async Task A_refund_after_the_lock_claws_back_in_the_month_of_the_refund()
    {
        var (ann, ben, deal) = await LockedJanuaryAsync();

        var result = await Api.RefundAsync(deal, 5_000m, Day(March, 6));

        Assert.True(result.Refund.CreatesClawback);
        Assert.Equal((30_000m, 5_000m, 25_000m), (result.Deal.CommissionableAmount, result.Deal.RefundedAmount, result.Deal.RemainingAmount));
        Assert.Equal(
            [(ann, "2026-03", "2026-01", 3_000m, 3.89m, 116.70m), (ben, "2026-03", "2026-01", 2_000m, 6m, 120.00m)],
            result.Clawbacks.Select(c => (c.RepId, c.Period, c.OriginalPeriod, c.RefundedCredit, c.RatePercent, c.Amount)));
        Assert.All(result.Clawbacks, c => Assert.Equal(result.Refund.Id, c.RefundId));
        Assert.StartsWith("Period 2026-01 is locked, so the refund is clawed back in 2026-03: ", result.Outcome, StringComparison.Ordinal);
        Assert.Contains("gives back 116.70 (3.89% of 3,000.00)", result.Outcome, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Each_clawback_raises_clawback_created_after_it_is_saved()
    {
        var (ann, ben, deal) = await LockedJanuaryAsync();

        var result = await Api.RefundAsync(deal, 5_000m, Day(March, 6));

        var events = Factory.Events.Received<ClawbackCreated>();
        Assert.Equal(result.Clawbacks.Select(c => c.Id).Order(), events.Select(e => e.ClawbackId).Order());
        Assert.Equal([(ann, 116.70m), (ben, 120m)], events.OrderBy(e => e.RepId).Select(e => (e.RepId, e.Amount)));
        Assert.All(events, e => Assert.Equal(("2026-03", "2026-01", deal), (e.Period, e.OriginalPeriod, e.DealId)));
    }

    [Fact]
    public async Task The_clawback_is_deducted_on_the_statement_of_the_refund_month()
    {
        var (ann, _, deal) = await LockedJanuaryAsync();
        await Api.CreateDealAsync(Day(March, 2), 24_000m, (ann, 100));
        await Api.RefundAsync(deal, 5_000m, Day(March, 6));

        await Api.RunAsync(March);
        var statement = await Api.StatementAsync(March, ann);

        Assert.Equal((24_000m, 800m, 116.70m, 683.30m), (statement.Sales, statement.Commission, statement.ClawbackTotal, statement.NetPayable));
        var line = Assert.Single(statement.Clawbacks);
        Assert.Equal(("2026-01", 3_000m, 116.70m), (line.OriginalPeriod, line.RefundedCredit, line.Amount));
        Assert.EndsWith($"less clawbacks of 116.70 for {line.DealReference}; net 683.30.", statement.Summary, StringComparison.Ordinal);
        Assert.Equal(0m, (await Api.StatementAsync(January, ann)).ClawbackTotal);
    }

    [Fact]
    public async Task Clawbacks_can_leave_a_month_owing()
    {
        var (_, ben, deal) = await LockedJanuaryAsync();
        await Api.RefundAsync(deal, 30_000m, Day(February, 2));

        var run = await Api.RunAsync(February);

        var statement = run.Statements.Single(s => s.RepId == ben);
        Assert.Equal((0m, 720m, -720m), (statement.Commission, statement.ClawbackTotal, statement.NetPayable));
        Assert.Equal(-1_420.20m, run.Period.TotalNetPayable);
    }

    [Fact]
    public async Task A_clawback_in_a_calculated_month_marks_it_for_another_run()
    {
        var (_, _, deal) = await LockedJanuaryAsync();
        await Api.RunAsync(February);

        await Api.RefundAsync(deal, 1_000m, Day(February, 20));

        var february = await Api.PeriodAsync(February);
        Assert.Equal((true, 2), (february.NeedsRerun, february.ClawbackCount));
    }

    [Fact]
    public async Task A_refund_cannot_be_dated_in_a_locked_month()
    {
        var (_, _, deal) = await LockedJanuaryAsync();
        await Api.CloseAsync(February);

        var response = await Api.PostRefundAsync(deal, 1_000m, Day(February, 20));

        Assert.Equal("period_locked", (await response.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Empty((await Api.ListAsync<ClawbackDto>("/api/clawbacks")).Items);
    }

    [Fact]
    public async Task A_refund_in_an_unlocked_month_changes_the_next_run_instead()
    {
        var plan = await Api.ActivePlanAsync();
        var ann = (await Api.CreateRepAsync(plan.Id)).Id;
        var deal = await Api.CreateDealAsync(Day(February, 8), 16_000m, (ann, 100));
        await Api.RunAsync(February);

        var result = await Api.RefundAsync(deal.Id, 4_000m, Day(March, 1));
        var rerun = await Api.RunAsync(February);

        Assert.Empty(result.Clawbacks);
        Assert.True((await Api.ListAsync<ClawbackDto>("/api/clawbacks")).Items.Count == 0);
        Assert.Equal((12_000m, 360m), (rerun.Statements[0].Sales, rerun.Statements[0].Commission));
    }

    [Fact]
    public async Task A_rep_who_earned_nothing_has_nothing_clawed_back()
    {
        var threshold = await Api.ActivePlanAsync(TierMethod.Marginal, (0, 0), (50_000, 5));
        var rep = (await Api.CreateRepAsync(threshold.Id)).Id;
        var deal = await Api.CreateDealAsync(Day(January, 5), 10_000m, (rep, 100));
        await Api.CloseAsync(January);

        var result = await Api.RefundAsync(deal.Id, 2_000m, Day(March, 2));

        Assert.Empty(result.Clawbacks);
        Assert.Equal($"Period 2026-01 is locked, but no rep earned commission on {deal.Reference} there, so nothing is clawed back.", result.Outcome);
    }

    [Fact]
    public async Task Several_refunds_on_a_locked_deal_each_claw_back()
    {
        var (ann, _, deal) = await LockedJanuaryAsync();

        await Api.RefundAsync(deal, 5_000m, Day(February, 6));
        await Api.RefundAsync(deal, 5_000m, Day(March, 6));
        var tooMuch = await Api.PostRefundAsync(deal, 20_000.01m, Day(March, 7));

        Assert.Equal("refund_exceeds_deal", (await tooMuch.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        var annClawbacks = await Api.ListAsync<ClawbackDto>($"/api/clawbacks?repId={ann}");
        Assert.Equal(["2026-03", "2026-02"], annClawbacks.Items.Select(c => c.Period));
    }

    [Fact]
    public async Task Clawbacks_are_listed_by_rep_deal_and_month()
    {
        var (ann, ben, deal) = await LockedJanuaryAsync();
        await Api.RefundAsync(deal, 5_000m, Day(March, 6));

        var byRep = await Api.ListAsync<ClawbackDto>($"/api/clawbacks?repId={ben}");
        var byDeal = await Api.ListAsync<ClawbackDto>($"/api/clawbacks?dealId={deal}&period=2026-03&originalPeriod=2026-01");
        var none = await Api.ListAsync<ClawbackDto>("/api/clawbacks?period=2026-02");
        var one = await Api.Client.GetOkAsync<ClawbackDto>($"/api/clawbacks/{byRep.Items[0].Id}");

        Assert.Equal(120m, Assert.Single(byRep.Items).Amount);
        Assert.Equal(2, byDeal.TotalCount);
        Assert.Empty(none.Items);
        Assert.Equal((ben, 120m), (one.RepId, one.Amount));
        Assert.Equal(1, (await Api.ListAsync<ClawbackDto>($"/api/clawbacks?repId={ann}")).TotalCount);
        await (await Api.Client.GetAsync("/api/clawbacks/99999")).ProblemAsync(HttpStatusCode.NotFound);
    }
}
