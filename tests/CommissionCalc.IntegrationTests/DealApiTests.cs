using System.Net;
using CommissionCalc.Application.Deals;
using CommissionCalc.Domain.Deals;
using CommissionCalc.IntegrationTests.Infrastructure;
using static CommissionCalc.IntegrationTests.Infrastructure.TestApi;

namespace CommissionCalc.IntegrationTests;

public class DealApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private async Task<(int Ann, int Ben)> TeamAsync()
    {
        var plan = await _api.ActivePlanAsync();
        return ((await _api.CreateRepAsync(plan.Id)).Id, (await _api.CreateRepAsync(plan.Id)).Id);
    }

    [Fact]
    public async Task A_deal_is_booked_in_its_month_and_split_between_reps()
    {
        var (ann, ben) = await TeamAsync();

        var response = await _api.PostDealAsync(Day(March, 10), 30_000m, (ann, 60), (ben, 40));

        var deal = await response.ReadAsync<DealDto>(HttpStatusCode.Created);
        Assert.Equal(("2026-03", DealStatus.Booked, 30_000m, 30_000m), (deal.Period, deal.Status, deal.CommissionableAmount, deal.RemainingAmount));
        Assert.Equal([(ann, 60m, 18_000m), (ben, 40m, 12_000m)], deal.Splits.Select(s => (s.RepId, s.SharePercent, s.Credited)));
        Assert.All(deal.Splits, s => Assert.Equal("Sales Rep 001", s.RepName));
        Assert.Equal($"/api/deals/{deal.Id}", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task Booking_a_deal_opens_its_month()
    {
        var (ann, _) = await TeamAsync();
        await _api.CreateDealAsync(Day(January, 20), 1_000m, (ann, 100));

        var period = await _api.PeriodAsync(January);

        Assert.Equal(CommissionCalc.Domain.Periods.PeriodStatus.Open, period.Status);
        Assert.True(period.DealCount >= 1);
    }

    [Fact]
    public async Task References_are_unique()
    {
        var (ann, _) = await TeamAsync();
        var request = DealRequest(Today, 500m, (ann, 100));
        await (await _api.Client.PostJsonAsync("/api/deals", request)).ReadAsync<DealDto>(HttpStatusCode.Created);

        var duplicate = await _api.Client.PostJsonAsync("/api/deals", request with { Reference = request.Reference!.ToLowerInvariant() });

        await duplicate.ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task The_split_must_add_up_to_100_without_repeating_a_rep()
    {
        var (ann, ben) = await TeamAsync();

        var short90 = await _api.PostDealAsync(Today, 1_000m, (ann, 60), (ben, 30));
        var repeated = await _api.PostDealAsync(Today, 1_000m, (ann, 50), (ann, 50));

        Assert.Equal("split_not_100", (await short90.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("duplicate_split_rep", (await repeated.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task Unknown_and_inactive_reps_cannot_be_credited()
    {
        var (ann, ben) = await TeamAsync();
        await _api.Client.PostAsync($"/api/reps/{ben}/deactivate", null);

        var unknown = await _api.PostDealAsync(Today, 1_000m, (ann, 50), (99999, 50));
        var inactive = await _api.PostDealAsync(Today, 1_000m, (ann, 50), (ben, 50));

        await unknown.ProblemAsync(HttpStatusCode.NotFound);
        Assert.Equal("rep_inactive", (await inactive.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task A_deal_is_recorded_once_it_has_closed()
    {
        var (ann, _) = await TeamAsync();

        var response = await _api.PostDealAsync(Today.AddDays(1), 1_000m, (ann, 100));

        Assert.Equal("close_date_in_future", (await response.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task Invalid_fields_are_reported_together()
    {
        var response = await _api.Client.PostJsonAsync("/api/deals", new CreateDealRequest("D 1", "", 0m, null, [new SplitRequest(null, 0)]));

        var problem = await response.ProblemAsync(HttpStatusCode.BadRequest);
        Assert.Equal(["Can only contain letters, digits and dashes."], problem.FieldErrors("reference"));
        Assert.Equal(["Required."], problem.FieldErrors("description"));
        Assert.Equal(["Must be greater than 0."], problem.FieldErrors("amount"));
        Assert.Equal(["Required."], problem.FieldErrors("closeDate"));
        Assert.Equal(["Required."], problem.FieldErrors("splits[0].repId"));
        Assert.Equal(["Must be greater than 0."], problem.FieldErrors("splits[0].sharePercent"));
    }

    [Fact]
    public async Task A_deal_can_be_changed_and_moved_to_another_month()
    {
        var (ann, ben) = await TeamAsync();
        var deal = await _api.CreateDealAsync(Day(March, 2), 10_000m, (ann, 100));

        var changed = await (await _api.Client.PutJsonAsync(
            $"/api/deals/{deal.Id}",
            new UpdateDealRequest("Renewal", 12_000m, Day(February, 27), [new SplitRequest(ann, 50), new SplitRequest(ben, 50)]))).ReadAsync<DealDto>();

        Assert.Equal(("Renewal", 12_000m, "2026-02"), (changed.Description, changed.Amount, changed.Period));
        Assert.Equal([6_000m, 6_000m], changed.Splits.Select(s => s.Credited));
    }

    [Fact]
    public async Task A_void_is_recorded_with_its_reason_and_happens_once()
    {
        var (ann, _) = await TeamAsync();
        var deal = await _api.CreateDealAsync(Today, 1_000m, (ann, 100));

        var voided = await (await _api.As("user2").Client.PostJsonAsync($"/api/deals/{deal.Id}/void", new VoidDealRequest("Entered twice"))).ReadAsync<DealDto>();
        var again = await _api.Client.PostAsync($"/api/deals/{deal.Id}/void", null);
        var change = await _api.Client.PutJsonAsync($"/api/deals/{deal.Id}", new UpdateDealRequest("x", 1m, Today, [new SplitRequest(ann, 100)]));

        Assert.Equal((DealStatus.Voided, "user2", "Entered twice"), (voided.Status, voided.VoidedBy, voided.VoidReason));
        Assert.Equal("invalid_status_transition", (await again.ProblemAsync(HttpStatusCode.Conflict)).Code());
        Assert.Equal("deal_voided", (await change.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task A_refund_in_an_open_month_lowers_the_commissionable_amount()
    {
        var (ann, ben) = await TeamAsync();
        var deal = await _api.CreateDealAsync(Day(March, 2), 16_000m, (ann, 50), (ben, 50));

        var result = await _api.RefundAsync(deal.Id, 4_000m, Today);

        Assert.Empty(result.Clawbacks);
        Assert.False(result.Refund.CreatesClawback);
        Assert.Equal((4_000m, 12_000m), (result.Deal.RefundedAmount, result.Deal.CommissionableAmount));
        Assert.Equal(
            $"Period 2026-03 is not locked, so the refund lowers the amount commission is paid on for {deal.Reference} to 12,000.00; run 2026-03 again to update its statements.",
            result.Outcome);
    }

    [Fact]
    public async Task Refunds_are_limited_to_what_is_left_and_dated_after_the_close()
    {
        var (ann, _) = await TeamAsync();
        var deal = await _api.CreateDealAsync(Day(March, 5), 1_000m, (ann, 100));

        var tooMuch = await _api.PostRefundAsync(deal.Id, 1_000.01m, Today);
        var early = await _api.PostRefundAsync(deal.Id, 10m, Day(March, 4));
        var future = await _api.PostRefundAsync(deal.Id, 10m, Today.AddDays(1));

        Assert.Equal("refund_exceeds_deal", (await tooMuch.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("refund_before_close", (await early.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("refund_in_future", (await future.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task A_deal_with_refunds_is_kept_as_it_is()
    {
        var (ann, _) = await TeamAsync();
        var deal = await _api.CreateDealAsync(Day(March, 5), 1_000m, (ann, 100));
        await _api.RefundAsync(deal.Id, 100m, Today);

        var voiding = await _api.Client.PostAsync($"/api/deals/{deal.Id}/void", null);

        Assert.Equal("deal_has_refunds", (await voiding.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        var read = await _api.Client.GetOkAsync<DealDto>($"/api/deals/{deal.Id}");
        Assert.Equal((100m, "user1"), (Assert.Single(read.Refunds).Amount, read.Refunds[0].RecordedBy));
    }

    [Fact]
    public async Task Deals_are_filtered_by_rep_month_dates_status_and_refunds()
    {
        var (ann, ben) = await TeamAsync();
        var february = await _api.CreateDealAsync(Day(February, 3), 1_000m, (ann, 100));
        var shared = await _api.CreateDealAsync(Day(March, 3), 2_000m, (ann, 50), (ben, 50));
        var voided = await _api.CreateDealAsync(Day(March, 4), 3_000m, (ann, 100));
        await _api.Client.PostAsync($"/api/deals/{voided.Id}/void", null);
        await _api.RefundAsync(shared.Id, 100m, Today);

        Assert.Equal([shared.Id], (await _api.ListAsync<DealDto>($"/api/deals?repId={ben}")).Items.Select(d => d.Id));
        Assert.Equal([february.Id], (await _api.ListAsync<DealDto>($"/api/deals?repId={ann}&period=2026-02")).Items.Select(d => d.Id));
        Assert.Equal([voided.Id, shared.Id], (await _api.ListAsync<DealDto>($"/api/deals?repId={ann}&closedFrom=2026-03-01&closedTo=2026-03-31")).Items.Select(d => d.Id));
        Assert.Equal([voided.Id], (await _api.ListAsync<DealDto>($"/api/deals?repId={ann}&status=Voided")).Items.Select(d => d.Id));
        Assert.Equal([shared.Id], (await _api.ListAsync<DealDto>($"/api/deals?repId={ann}&hasRefunds=true")).Items.Select(d => d.Id));
        Assert.Equal([february.Id], (await _api.ListAsync<DealDto>($"/api/deals?search={february.Reference}")).Items.Select(d => d.Id));
    }

    [Fact]
    public async Task Deal_lists_are_paged_newest_close_first()
    {
        var (ann, _) = await TeamAsync();
        for (var day = 1; day <= 3; day++)
        {
            await _api.CreateDealAsync(Day(March, day), 100m * day, (ann, 100));
        }

        var page = await _api.ListAsync<DealDto>($"/api/deals?repId={ann}&pageSize=2&page=1");

        Assert.Equal((3, 2, true), (page.TotalCount, page.TotalPages, page.HasNextPage));
        Assert.Equal([Day(March, 3), Day(March, 2)], page.Items.Select(d => d.CloseDate));
    }
}
