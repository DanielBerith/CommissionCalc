using System.Net;
using CommissionCalc.Application.Deals;
using CommissionCalc.Application.Statements;
using CommissionCalc.Domain.Periods;
using CommissionCalc.IntegrationTests.Infrastructure;
using static CommissionCalc.IntegrationTests.Infrastructure.TestApi;

namespace CommissionCalc.IntegrationTests;

public class ConcurrencyTests : IsolatedApiTests<ApiFactory>
{
    private async Task<int> RepAsync() => (await Api.CreateRepAsync((await Api.ActivePlanAsync()).Id)).Id;

    [Fact]
    public async Task The_same_reference_booked_at_once_is_booked_once()
    {
        var rep = await RepAsync();
        var request = DealRequest(Day(March, 2), 1_000m, (rep, 100));

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Api.As($"user{i}").Client.PostJsonAsync("/api/deals", request)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Runs_of_the_same_month_at_once_follow_each_other()
    {
        var rep = await RepAsync();
        await Api.CreateDealAsync(Day(February, 2), 10_000m, (rep, 100));

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => Api.As($"user{i}").PostRunAsync(February)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(5, (await Api.PeriodAsync(February)).RunCount);
        var statement = Assert.Single((await Api.ListAsync<StatementSummaryDto>("/api/statements?period=2026-02")).Items);
        Assert.Equal((300m, 5), (statement.Commission, statement.RunNumber));
        Assert.Equal([1, 2, 3, 4, 5], Factory.Events.Received<PeriodCalculated>().Select(e => e.RunNumber).Order());
    }

    [Fact]
    public async Task A_deal_booked_while_the_month_is_locked_is_either_in_the_last_run_or_refused()
    {
        var rep = await RepAsync();
        await Api.CreateDealAsync(Day(February, 2), 10_000m, (rep, 100));
        await Api.RunAsync(February);

        var locking = Api.As("user9").PostLockAsync(February);
        var booking = Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Api.PostDealAsync(Day(February, 20), 500m, (rep, 100))));
        var (lockResult, bookings) = (await locking, await booking);

        var booked = bookings.Count(b => b.StatusCode == HttpStatusCode.Created);
        var period = await Api.PeriodAsync(February);
        if (lockResult.StatusCode == HttpStatusCode.OK)
        {
            Assert.Equal(0, booked);
            Assert.All(bookings, b => Assert.Equal(HttpStatusCode.UnprocessableEntity, b.StatusCode));
        }
        else
        {
            Assert.Equal("period_needs_rerun", (await lockResult.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
            Assert.True(booked > 0);
            Assert.Equal((PeriodStatus.Calculated, true), (period.Status, period.NeedsRerun));
        }

        Assert.Equal(1 + booked, period.DealCount);
    }

    [Fact]
    public async Task Refunds_at_once_never_return_more_than_the_deal()
    {
        var rep = await RepAsync();
        var deal = await Api.CreateDealAsync(Day(March, 2), 1_000m, (rep, 100));

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Api.PostRefundAsync(deal.Id, 300m, Today)));

        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(2, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));
        var read = await Api.Client.GetOkAsync<DealDto>($"/api/deals/{deal.Id}");
        Assert.Equal((900m, 100m, 3), (read.RefundedAmount, read.RemainingAmount, read.Refunds.Count));
    }
}
