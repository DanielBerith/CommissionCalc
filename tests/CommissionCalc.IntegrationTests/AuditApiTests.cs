using CommissionCalc.Application.Audit;
using CommissionCalc.Domain.Auditing;
using CommissionCalc.IntegrationTests.Infrastructure;
using static CommissionCalc.IntegrationTests.Infrastructure.TestApi;

namespace CommissionCalc.IntegrationTests;

public class AuditApiTests : IsolatedApiTests<ApiFactory>
{
    private Task<CommissionCalc.Application.Common.PagedResult<AuditEntryDto>> AuditAsync(string query) =>
        Api.ListAsync<AuditEntryDto>($"/api/audit?{query}");

    [Fact]
    public async Task A_deal_is_audited_with_its_splits()
    {
        var plan = await Api.ActivePlanAsync();
        var (ann, ben) = ((await Api.CreateRepAsync(plan.Id)).Id, (await Api.CreateRepAsync(plan.Id)).Id);

        var deal = await Api.As("user4").CreateDealAsync(Day(March, 2), 10_000m, (ann, 70), (ben, 30));

        var created = Assert.Single((await AuditAsync($"entityType=Deal&entityId={deal.Id}")).Items);
        Assert.Equal((AuditAction.Created, "Deal created", "user4"), (created.Action, created.Summary, created.Actor));
        Assert.Equal(10_000m, created.Changes.GetProperty("Amount").GetDecimal());
        Assert.Equal(2, (await AuditAsync("entityType=DealSplit&actor=user4")).TotalCount);
    }

    [Fact]
    public async Task Runs_and_locks_are_audited_on_the_period_and_its_statements()
    {
        var plan = await Api.ActivePlanAsync();
        var rep = (await Api.CreateRepAsync(plan.Id)).Id;
        await Api.CreateDealAsync(Day(February, 2), 10_000m, (rep, 100));

        await Api.As("user5").RunAsync(February);
        await Api.As("user6").LockAsync(February);

        var period = await AuditAsync("entityType=CommissionPeriod&actor=user6");
        Assert.Equal("Status changed from Calculated to Locked", Assert.Single(period.Items).Summary);
        Assert.Contains((await AuditAsync("entityType=CommissionPeriod&actor=user5")).Items, e => e.Summary == "Status changed from Open to Calculated");
        Assert.Equal("CommissionStatement created", Assert.Single((await AuditAsync("entityType=CommissionStatement&actor=user5")).Items).Summary);
        Assert.Equal("Status changed from Draft to Final", Assert.Single((await AuditAsync("entityType=CommissionStatement&actor=user6")).Items).Summary);
    }

    [Fact]
    public async Task Refunds_clawbacks_and_plan_assignments_are_audited()
    {
        var plan = await Api.ActivePlanAsync();
        var rep = (await Api.CreateRepAsync(plan.Id)).Id;
        var deal = await Api.CreateDealAsync(Day(January, 2), 10_000m, (rep, 100));
        await Api.CloseAsync(January);

        await Api.As("user7").RefundAsync(deal.Id, 1_000m, Day(March, 2));

        var refund = Assert.Single((await AuditAsync("entityType=Refund&actor=user7")).Items);
        Assert.True(refund.Changes.GetProperty("CreatesClawback").GetBoolean());
        var clawback = Assert.Single((await AuditAsync("entityType=Clawback&actor=user7")).Items);
        Assert.Equal(30m, clawback.Changes.GetProperty("Amount").GetDecimal());
        Assert.Equal(1, (await AuditAsync("entityType=PlanAssignment&action=Created")).TotalCount);
    }

    [Fact]
    public async Task Status_and_activity_changes_read_as_sentences()
    {
        var plan = await Api.CreatePlanAsync();
        await Api.PostActivatePlanAsync(plan.Id);
        var rep = await Api.CreateRepAsync();
        await Api.Client.PostAsync($"/api/reps/{rep.Id}/deactivate", null);

        Assert.Equal(
            ["Status changed from Draft to Active", "CommissionPlan created"],
            (await AuditAsync($"entityType=CommissionPlan&entityId={plan.Id}")).Items.Select(e => e.Summary));
        Assert.Equal("SalesRep deactivated", (await AuditAsync($"entityType=SalesRep&entityId={rep.Id}")).Items[0].Summary);
    }
}
