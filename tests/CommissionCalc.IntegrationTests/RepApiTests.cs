using System.Net;
using CommissionCalc.Application.Reps;
using CommissionCalc.IntegrationTests.Infrastructure;
using static CommissionCalc.IntegrationTests.Infrastructure.TestApi;

namespace CommissionCalc.IntegrationTests;

public class RepApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task A_new_rep_is_active_without_a_plan()
    {
        var code = UniqueCode("r-");

        var rep = await (await _api.PostRepAsync(code)).ReadAsync<RepDto>(HttpStatusCode.Created);

        Assert.Equal((code.ToUpperInvariant(), true, (int?)null), (rep.Code, rep.IsActive, rep.CurrentPlanId));
        Assert.Empty(rep.Assignments);
        await (await _api.PostRepAsync(code)).ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task A_rep_is_renamed()
    {
        var rep = await _api.CreateRepAsync();

        var renamed = await (await _api.Client.PutJsonAsync($"/api/reps/{rep.Id}", new RenameRepRequest("Sales Rep 777"))).ReadAsync<RepDto>();

        Assert.Equal("Sales Rep 777", renamed.Name);
    }

    [Fact]
    public async Task A_rep_is_deactivated_and_activated_once_each()
    {
        var rep = await _api.CreateRepAsync();

        var inactive = await (await _api.Client.PostAsync($"/api/reps/{rep.Id}/deactivate", null)).ReadAsync<RepDto>();
        var twice = await _api.Client.PostAsync($"/api/reps/{rep.Id}/deactivate", null);
        var active = await (await _api.Client.PostAsync($"/api/reps/{rep.Id}/activate", null)).ReadAsync<RepDto>();

        Assert.False(inactive.IsActive);
        Assert.Equal("rep_already_inactive", (await twice.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.True(active.IsActive);
    }

    [Fact]
    public async Task Plans_are_assigned_from_a_month_and_the_current_one_is_shown()
    {
        var (standard, senior) = (await _api.ActivePlanAsync(), await _api.ActivePlanAsync());
        var rep = await _api.CreateRepAsync(standard.Id, January);

        var promoted = await _api.AssignAsync(rep.Id, senior.Id, new CommissionCalc.Domain.Common.SalesPeriod(2026, 4));

        Assert.Equal((standard.Id, standard.Code), (promoted.CurrentPlanId, promoted.CurrentPlanCode));
        Assert.Equal([("2026-01", standard.Code), ("2026-04", senior.Code)], promoted.Assignments.Select(a => (a.EffectiveFrom, a.PlanCode)));
        Assert.All(promoted.Assignments, a => Assert.Equal("user1", a.AssignedBy));
    }

    [Fact]
    public async Task Only_active_plans_can_be_assigned()
    {
        var draft = await _api.CreatePlanAsync();
        var rep = await _api.CreateRepAsync();

        var response = await _api.PostAssignAsync(rep.Id, draft.Id, March);

        Assert.Equal("plan_not_active", (await response.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task Assigning_the_plan_already_in_force_is_refused()
    {
        var plan = await _api.ActivePlanAsync();
        var rep = await _api.CreateRepAsync(plan.Id, January);

        var response = await _api.PostAssignAsync(rep.Id, plan.Id, March);

        Assert.Equal("plan_already_assigned", (await response.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task An_assignment_needs_a_known_plan_and_a_month()
    {
        var rep = await _api.CreateRepAsync();

        var unknownPlan = await _api.PostAssignAsync(rep.Id, 99999, March);
        var badMonth = await _api.Client.PostJsonAsync($"/api/reps/{rep.Id}/plan", new AssignPlanRequest(1, "March"));
        var unknownRep = await _api.PostAssignAsync(99999, 1, March);

        await unknownPlan.ProblemAsync(HttpStatusCode.NotFound);
        Assert.Equal(["Must be a month in the form yyyy-MM."], (await badMonth.ProblemAsync(HttpStatusCode.BadRequest)).FieldErrors("effectiveFrom"));
        await unknownRep.ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Reps_are_filtered_by_current_plan_activity_and_search()
    {
        var plan = await _api.ActivePlanAsync();
        var onPlan = await _api.CreateRepAsync(plan.Id, January);
        var later = await _api.CreateRepAsync(plan.Id, new CommissionCalc.Domain.Common.SalesPeriod(2026, 5));
        var left = await _api.CreateRepAsync(plan.Id, January);
        await _api.Client.PostAsync($"/api/reps/{left.Id}/deactivate", null);

        var current = await _api.ListAsync<RepDto>($"/api/reps?planId={plan.Id}");
        var activeOnPlan = await _api.ListAsync<RepDto>($"/api/reps?planId={plan.Id}&isActive=true");
        var withoutPlan = await _api.ListAsync<RepDto>($"/api/reps?hasPlan=false&search={later.Code}");
        var bySearch = await _api.ListAsync<RepDto>($"/api/reps?search={onPlan.Code.ToLowerInvariant()}");

        Assert.Equal([onPlan.Id, left.Id], current.Items.Select(r => r.Id).Order());
        Assert.Equal(onPlan.Id, Assert.Single(activeOnPlan.Items).Id);
        Assert.Equal(later.Id, Assert.Single(withoutPlan.Items).Id);
        Assert.Equal(onPlan.Id, Assert.Single(bySearch.Items).Id);
    }

    [Fact]
    public async Task Asking_for_a_plan_and_for_no_plan_at_once_is_invalid()
    {
        var response = await _api.Client.GetAsync("/api/reps?planId=1&hasPlan=false");

        Assert.Equal(["Cannot be false together with planId."], (await response.ProblemAsync(HttpStatusCode.BadRequest)).FieldErrors("hasPlan"));
    }
}
