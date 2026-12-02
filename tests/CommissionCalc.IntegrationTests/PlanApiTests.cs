using System.Net;
using CommissionCalc.Application.Plans;
using CommissionCalc.Domain.Plans;
using CommissionCalc.IntegrationTests.Infrastructure;
using static CommissionCalc.IntegrationTests.Infrastructure.TestApi;

namespace CommissionCalc.IntegrationTests;

public class PlanApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task A_new_plan_is_a_draft_showing_its_tier_ranges()
    {
        var response = await _api.PostPlanAsync(new CreatePlanRequest("std-x1", "Standard", TierMethod.Marginal, [new(0, 3), new(20_000, 5)]));

        var plan = await response.ReadAsync<PlanDto>(HttpStatusCode.Created);
        Assert.Equal(("STD-X1", PlanStatus.Draft, 0), (plan.Code, plan.Status, plan.RepsOnPlan));
        Assert.Equal([new TierDto(0, 20_000, 3), new TierDto(20_000, null, 5)], plan.Tiers);
        Assert.Equal("Marginal: 3% from 0.00 to 20,000.00; 5% from 20,000.00", plan.Description);
        Assert.Equal($"/api/plans/{plan.Id}", response.Headers.Location?.ToString());
        var read = await _api.Client.GetOkAsync<PlanDto>($"/api/plans/{plan.Id}");
        Assert.Equal((plan.Code, plan.Description), (read.Code, read.Description));
    }

    [Fact]
    public async Task Plan_codes_are_unique()
    {
        var plan = await _api.CreatePlanAsync();

        var response = await _api.PostPlanAsync(PlanRequest() with { Code = plan.Code.ToLowerInvariant() });

        await response.ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Tiers_that_break_the_rules_are_refused_with_a_code()
    {
        var notZero = await _api.PostPlanAsync(PlanRequest(TierMethod.Marginal, (100, 3)));
        var descending = await _api.PostPlanAsync(PlanRequest(TierMethod.Marginal, (0, 3), (10_000, 2)));
        var unordered = await _api.PostPlanAsync(PlanRequest(TierMethod.Marginal, (0, 3), (10_000, 4), (5_000, 5)));

        Assert.Equal("first_tier_not_zero", (await notZero.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("tier_rate_lower", (await descending.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("tiers_not_ascending", (await unordered.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task Only_a_draft_can_be_changed()
    {
        var plan = await _api.CreatePlanAsync();
        var update = new UpdatePlanRequest("Changed", TierMethod.Retroactive, [new(0, 2), new(10_000, 4)]);

        var changed = await (await _api.Client.PutJsonAsync($"/api/plans/{plan.Id}", update)).ReadAsync<PlanDto>();
        await _api.PostActivatePlanAsync(plan.Id);
        var refused = await _api.Client.PutJsonAsync($"/api/plans/{plan.Id}", update);

        Assert.Equal(("Changed", TierMethod.Retroactive, 2), (changed.Name, changed.Method, changed.Tiers.Count));
        Assert.Equal("plan_not_draft", (await refused.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task A_plan_is_activated_and_retired_once()
    {
        var plan = await _api.CreatePlanAsync();

        var active = await (await _api.PostActivatePlanAsync(plan.Id)).ReadAsync<PlanDto>();
        var again = await _api.PostActivatePlanAsync(plan.Id);
        var retired = await (await _api.Client.PostAsync($"/api/plans/{plan.Id}/retire", null)).ReadAsync<PlanDto>();

        Assert.Equal(PlanStatus.Active, active.Status);
        Assert.Equal([PlanStatus.Retired], active.AllowedTransitions);
        Assert.Equal("invalid_status_transition", (await again.ProblemAsync(HttpStatusCode.Conflict)).Code());
        Assert.Equal(PlanStatus.Retired, retired.Status);
        Assert.NotNull(retired.RetiredAt);
    }

    [Fact]
    public async Task A_draft_cannot_be_retired()
    {
        var plan = await _api.CreatePlanAsync();

        var response = await _api.Client.PostAsync($"/api/plans/{plan.Id}/retire", null);

        var problem = await response.ProblemAsync(HttpStatusCode.Conflict);
        Assert.Equal("Commission plan cannot move from Draft to Retired.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_copy_is_a_new_draft_with_the_same_tiers()
    {
        var plan = await _api.ActivePlanAsync(TierMethod.Retroactive, (0, 4), (30_000, 6));
        var code = UniqueCode("COPY");

        var response = await _api.Client.PostJsonAsync($"/api/plans/{plan.Id}/copy", new CopyPlanRequest(code, null));

        var copy = await response.ReadAsync<PlanDto>(HttpStatusCode.Created);
        Assert.Equal((code, plan.Name, PlanStatus.Draft, TierMethod.Retroactive), (copy.Code, copy.Name, copy.Status, copy.Method));
        Assert.Equal(plan.Tiers, copy.Tiers);
        await (await _api.Client.PostJsonAsync($"/api/plans/{plan.Id}/copy", new CopyPlanRequest(code, null))).ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Calculating_shows_the_commission_tier_by_tier()
    {
        var plan = await _api.CreatePlanAsync();

        var result = await _api.Client.GetOkAsync<PlanCalculationDto>($"/api/plans/{plan.Id}/calculate?sales=62000");

        Assert.Equal((62_000m, 3_060m, 4.94m), (result.Sales, result.Commission, result.EffectiveRate));
        Assert.Equal([600m, 1_500m, 960m], result.Lines.Select(l => l.Commission));
    }

    [Fact]
    public async Task Calculating_needs_sales_of_zero_or_more()
    {
        var plan = await _api.CreatePlanAsync();

        var missing = await _api.Client.GetAsync($"/api/plans/{plan.Id}/calculate");
        var negative = await _api.Client.GetAsync($"/api/plans/{plan.Id}/calculate?sales=-1");

        Assert.Equal(["Required."], (await missing.ProblemAsync(HttpStatusCode.BadRequest)).FieldErrors("sales"));
        Assert.Equal(["Must be at least 0."], (await negative.ProblemAsync(HttpStatusCode.BadRequest)).FieldErrors("sales"));
        await (await _api.Client.GetAsync("/api/plans/99999/calculate?sales=10")).ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Plans_are_filtered_by_search_status_and_method()
    {
        var marker = UniqueCode("FIND");
        var draft = await _api.CreatePlanAsync(PlanRequest() with { Code = marker + "-A" });
        var active = await _api.CreatePlanAsync(PlanRequest(TierMethod.Retroactive) with { Code = marker + "-B" });
        await _api.PostActivatePlanAsync(active.Id);

        var all = await _api.ListAsync<PlanDto>($"/api/plans?search={marker}");
        var drafts = await _api.ListAsync<PlanDto>($"/api/plans?search={marker}&status=Draft");
        var retroactive = await _api.ListAsync<PlanDto>($"/api/plans?search={marker}&method=Retroactive");

        Assert.Equal(2, all.TotalCount);
        Assert.Equal(draft.Id, Assert.Single(drafts.Items).Id);
        Assert.Equal(active.Id, Assert.Single(retroactive.Items).Id);
    }

    [Fact]
    public async Task The_number_of_reps_on_a_plan_follows_the_current_month()
    {
        var plan = await _api.ActivePlanAsync();
        await _api.CreateRepAsync(plan.Id, January);
        await _api.CreateRepAsync(plan.Id, new CommissionCalc.Domain.Common.SalesPeriod(2026, 4));

        var shown = await _api.Client.GetOkAsync<PlanDto>($"/api/plans/{plan.Id}");

        Assert.Equal(1, shown.RepsOnPlan);
    }
}
