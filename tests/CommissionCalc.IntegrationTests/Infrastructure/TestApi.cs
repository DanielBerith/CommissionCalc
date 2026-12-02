using System.Net;
using CommissionCalc.Application.Common;
using CommissionCalc.Application.Deals;
using CommissionCalc.Application.Periods;
using CommissionCalc.Application.Plans;
using CommissionCalc.Application.Reps;
using CommissionCalc.Application.Statements;
using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Plans;

namespace CommissionCalc.IntegrationTests.Infrastructure;

/// <summary>
/// Shortcuts for setting up plans, reps and deals and for running and locking months through the HTTP API.
/// Records get codes of their own, so tests sharing a database do not see each other's.
/// </summary>
public sealed class TestApi(ApiFactory factory, string actor)
{
    public static readonly DateOnly Today = DateOnly.FromDateTime(ApiFactory.StartTime.UtcDateTime);
    public static readonly SalesPeriod March = new(2026, 3);
    public static readonly SalesPeriod February = new(2026, 2);
    public static readonly SalesPeriod January = new(2026, 1);
    public static readonly SalesPeriod December = new(2025, 12);

    public HttpClient Client { get; } = factory.ClientFor(actor);

    public TestApi As(string otherActor) => new(factory, otherActor);

    public static string UniqueCode(string prefix) => $"{prefix}{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

    public static DateOnly Day(SalesPeriod period, int day) => period.Start.AddDays(day - 1);

    /// <summary>A plan request with its own code: by default 3% to 20,000, 5% to 50,000 and 8% above.</summary>
    public static CreatePlanRequest PlanRequest(TierMethod method = TierMethod.Marginal, params (decimal From, decimal Rate)[] tiers) =>
        new(
            UniqueCode("PLAN"),
            "Plan",
            method,
            (tiers.Length == 0 ? [(0, 3), (20_000, 5), (50_000, 8)] : tiers).Select(t => new TierRequest(t.From, t.Rate)).ToList());

    public Task<HttpResponseMessage> PostPlanAsync(CreatePlanRequest request) => Client.PostJsonAsync("/api/plans", request);

    public async Task<PlanDto> CreatePlanAsync(CreatePlanRequest? request = null) =>
        await (await PostPlanAsync(request ?? PlanRequest())).ReadAsync<PlanDto>(HttpStatusCode.Created);

    public Task<HttpResponseMessage> PostActivatePlanAsync(int id) => Client.PostAsync($"/api/plans/{id}/activate", null);

    /// <summary>An active plan, ready to be assigned.</summary>
    public async Task<PlanDto> ActivePlanAsync(TierMethod method = TierMethod.Marginal, params (decimal From, decimal Rate)[] tiers) =>
        await (await PostActivatePlanAsync((await CreatePlanAsync(PlanRequest(method, tiers))).Id)).ReadAsync<PlanDto>();

    public Task<HttpResponseMessage> PostRepAsync(string? code = null) =>
        Client.PostJsonAsync("/api/reps", new CreateRepRequest(code ?? UniqueCode("R"), "Sales Rep 001"));

    /// <summary>A rep, on the given plan from the given month when there is one.</summary>
    public async Task<RepDto> CreateRepAsync(int? planId = null, SalesPeriod? from = null)
    {
        var rep = await (await PostRepAsync()).ReadAsync<RepDto>(HttpStatusCode.Created);
        return planId is { } plan ? await AssignAsync(rep.Id, plan, from ?? December) : rep;
    }

    public Task<HttpResponseMessage> PostAssignAsync(int repId, int planId, SalesPeriod from) =>
        Client.PostJsonAsync($"/api/reps/{repId}/plan", new AssignPlanRequest(planId, from.ToString()));

    public async Task<RepDto> AssignAsync(int repId, int planId, SalesPeriod from) =>
        await (await PostAssignAsync(repId, planId, from)).ReadAsync<RepDto>();

    public Task<HttpResponseMessage> PostDealAsync(DateOnly closeDate, decimal amount, params (int RepId, decimal Share)[] splits) =>
        Client.PostJsonAsync("/api/deals", DealRequest(closeDate, amount, splits));

    public static CreateDealRequest DealRequest(DateOnly closeDate, decimal amount, params (int RepId, decimal Share)[] splits) =>
        new(UniqueCode("D-"), "Deal", amount, closeDate, splits.Select(s => new SplitRequest(s.RepId, s.Share)).ToList());

    public async Task<DealDto> CreateDealAsync(DateOnly closeDate, decimal amount, params (int RepId, decimal Share)[] splits) =>
        await (await PostDealAsync(closeDate, amount, splits)).ReadAsync<DealDto>(HttpStatusCode.Created);

    public Task<HttpResponseMessage> PostRefundAsync(int dealId, decimal amount, DateOnly date, string? reason = null) =>
        Client.PostJsonAsync($"/api/deals/{dealId}/refunds", new RefundRequest(amount, date, reason));

    public async Task<RefundResultDto> RefundAsync(int dealId, decimal amount, DateOnly date) =>
        await (await PostRefundAsync(dealId, amount, date)).ReadAsync<RefundResultDto>(HttpStatusCode.Created);

    public Task<HttpResponseMessage> PostRunAsync(SalesPeriod period) => Client.PostAsync($"/api/periods/{period}/run", null);

    public async Task<PeriodRunDto> RunAsync(SalesPeriod period) => await (await PostRunAsync(period)).ReadAsync<PeriodRunDto>();

    public Task<HttpResponseMessage> PostLockAsync(SalesPeriod period) => Client.PostAsync($"/api/periods/{period}/lock", null);

    public async Task<PeriodDto> LockAsync(SalesPeriod period) => await (await PostLockAsync(period)).ReadAsync<PeriodDto>();

    /// <summary>Runs and locks a month.</summary>
    public async Task<PeriodDto> CloseAsync(SalesPeriod period)
    {
        await RunAsync(period);
        return await LockAsync(period);
    }

    public Task<PeriodDto> PeriodAsync(SalesPeriod period) => Client.GetOkAsync<PeriodDto>($"/api/periods/{period}");

    public async Task<StatementDto> StatementAsync(SalesPeriod period, int repId)
    {
        var summary = Assert.Single((await ListAsync<StatementSummaryDto>($"/api/statements?period={period}&repId={repId}")).Items);
        return await Client.GetOkAsync<StatementDto>($"/api/statements/{summary.Id}");
    }

    public Task<PagedResult<T>> ListAsync<T>(string url) => Client.GetOkAsync<PagedResult<T>>(url);
}
