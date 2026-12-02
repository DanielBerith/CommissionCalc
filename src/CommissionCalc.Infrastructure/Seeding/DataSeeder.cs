using CommissionCalc.Application.Common;
using CommissionCalc.Application.Deals;
using CommissionCalc.Application.Periods;
using CommissionCalc.Application.Plans;
using CommissionCalc.Application.Reps;
using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Plans;
using CommissionCalc.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CommissionCalc.Infrastructure.Seeding;

/// <summary>
/// Loads sample data into an empty database through the application services, so runs, locks and clawbacks are
/// worked out exactly as they would be through the API. Months are relative to the current one (M):
/// <list type="bullet">
/// <item>M-3 and M-2 are locked; M-2 was run twice, around a refund recorded before its lock;</item>
/// <item>M-1 is calculated but needs another run, because a deal was booked after its run;</item>
/// <item>M is open, with deals but no run yet;</item>
/// <item>a marginal and a retroactive plan, a retired plan still on locked statements, and a draft plan;</item>
/// <item>a rep promoted to another plan this month, a rep moved off the retired plan, a rep who has left and a
/// new rep without a plan;</item>
/// <item>deals split between reps, a voided deal, and refunds before and after the deal's month was locked,
/// the later ones creating clawbacks in M-1 and M, one of them for the rep who has left.</item>
/// </list>
/// </summary>
public sealed class DataSeeder(
    AppDbContext db,
    TimeProvider timeProvider,
    PlanService plans,
    RepService reps,
    DealService deals,
    PeriodService periods)
{
    private readonly Dictionary<string, int> _plans = [];
    private readonly Dictionary<string, int> _reps = [];
    private readonly Dictionary<string, int> _deals = [];
    private SalesPeriod _current;

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        if (await db.CommissionPlans.AnyAsync(cancellationToken))
        {
            return;
        }

        _current = SalesPeriod.Of(timeProvider.Today());
        var (m3, m2, m1) = (Month(-3), Month(-2), Month(-1));

        await SeedPlansAsync(cancellationToken);
        await SeedRepsAsync(m3, cancellationToken);

        await DealAsync("D-1001", "Annual licence renewal, Customer A", 18_000m, m3, 3, [("R-001", 100)], cancellationToken);
        await DealAsync("D-1002", "Hardware rollout, Customer B", 30_000m, m3, 10, [("R-001", 60), ("R-002", 40)], cancellationToken);
        await DealAsync("D-1003", "Support contract, Customer C", 45_000m, m3, 15, [("R-002", 100)], cancellationToken);
        await DealAsync("D-1004", "Training package, Customer D", 12_000m, m3, 20, [("R-004", 100)], cancellationToken);
        await DealAsync("D-1005", "Starter licences, Customer E", 9_000m, m3, 22, [("R-005", 100)], cancellationToken);
        await DealAsync("D-1006", "Consulting days, Customer F", 22_000m, m3, 25, [("R-003", 100)], cancellationToken);

        await DealAsync("D-1007", "Platform upgrade, Customer G", 55_000m, m2, 5, [("R-001", 100)], cancellationToken);
        await DealAsync("D-1008", "Extra seats, Customer H", 16_000m, m2, 8, [("R-003", 50), ("R-004", 50)], cancellationToken);
        await DealAsync("D-1009", "Multi-year agreement, Customer I", 62_000m, m2, 12, [("R-002", 100)], cancellationToken);
        await DealAsync("D-1010", "Add-on module, Customer J", 7_500m, m2, 18, [("R-005", 100)], cancellationToken);
        await DealAsync("D-1011", "Data migration, Customer K", 10_000m, m2, 25, [("R-001", 70), ("R-003", 30)], cancellationToken);

        await periods.RunAsync(m3.ToString(), cancellationToken);
        await periods.LockAsync(m3.ToString(), cancellationToken);

        // M-2 is run, then a refund lowers one of its deals before the lock, so it is run again.
        await periods.RunAsync(m2.ToString(), cancellationToken);
        await RefundAsync("D-1008", 4_000m, m2.Start.AddDays(19), "Four seats returned", cancellationToken);
        await periods.RunAsync(m2.ToString(), cancellationToken);
        await periods.LockAsync(m2.ToString(), cancellationToken);

        await AssignAsync("R-004", "STD", m1, cancellationToken);
        await plans.RetireAsync(_plans["LEGACY"], cancellationToken);

        // D-1002's month is locked, so its refund creates clawbacks in the month of the refund.
        await RefundAsync("D-1002", 5_000m, m1.Start.AddDays(5), "Part of the hardware returned", cancellationToken);

        await DealAsync("D-1012", "Renewal with upgrade, Customer L", 24_000m, m1, 4, [("R-001", 100)], cancellationToken);
        await DealAsync("D-1013", "Enterprise licence, Customer M", 40_000m, m1, 9, [("R-002", 50), ("R-003", 50)], cancellationToken);
        await DealAsync("D-1014", "Managed service, Customer N", 21_000m, m1, 14, [("R-004", 100)], cancellationToken);
        await DealAsync("D-1015", "Pilot project, Customer O", 8_000m, m1, 16, [("R-003", 100)], cancellationToken);
        await deals.VoidAsync(_deals["D-1015"], new VoidDealRequest("Customer cancelled before the order was confirmed"), cancellationToken);
        await periods.RunAsync(m1.ToString(), cancellationToken);
        await DealAsync("D-1016", "Small expansion, Customer P", 6_500m, m1, 27, [("R-001", 100)], cancellationToken);

        await RefundAsync("D-1010", 7_500m, timeProvider.Today(), "Module returned in full", cancellationToken);
        await AssignAsync("R-003", "SENIOR", _current, cancellationToken);
        await DealAsync("D-1017", "Licence renewal, Customer Q", 14_000m, _current, 1, [("R-003", 100)], cancellationToken);
        await DealAsync("D-1018", "Hosting contract, Customer R", 26_000m, _current, timeProvider.Today().Day, [("R-002", 80), ("R-001", 20)], cancellationToken);
        await reps.DeactivateAsync(_reps["R-005"], cancellationToken);
    }

    private async Task SeedPlansAsync(CancellationToken cancellationToken)
    {
        await PlanAsync("STD", "Standard plan", TierMethod.Marginal, [(0, 3), (20_000, 5), (50_000, 8)], cancellationToken);
        await PlanAsync("SENIOR", "Senior plan", TierMethod.Retroactive, [(0, 4), (30_000, 6), (60_000, 9)], cancellationToken);
        await PlanAsync("LEGACY", "Legacy plan, no commission on the first 5,000", TierMethod.Marginal, [(0, 0), (5_000, 5)], cancellationToken);
        foreach (var code in new[] { "STD", "SENIOR", "LEGACY" })
        {
            await plans.ActivateAsync(_plans[code], cancellationToken);
        }

        var next = await plans.CopyAsync(_plans["STD"], new CopyPlanRequest("STD-NEXT", "Standard plan, next year"), cancellationToken);
        await plans.UpdateAsync(
            next.Id,
            new UpdatePlanRequest("Standard plan, next year", TierMethod.Marginal, Tiers([(0, 3), (25_000, 5.5m), (60_000, 8.5m)])),
            cancellationToken);
        _plans["STD-NEXT"] = next.Id;
    }

    private async Task SeedRepsAsync(SalesPeriod from, CancellationToken cancellationToken)
    {
        foreach (var (code, plan) in new[] { ("R-001", "STD"), ("R-002", "SENIOR"), ("R-003", "STD"), ("R-004", "LEGACY"), ("R-005", "STD"), ("R-006", null) })
        {
            var rep = await reps.CreateAsync(new CreateRepRequest(code, $"Sales Rep {code[2..]}"), cancellationToken);
            _reps[code] = rep.Id;
            if (plan is not null)
            {
                await AssignAsync(code, plan, from, cancellationToken);
            }
        }
    }

    private async Task PlanAsync(string code, string name, TierMethod method, (decimal From, decimal Rate)[] tiers, CancellationToken cancellationToken)
    {
        var plan = await plans.CreateAsync(new CreatePlanRequest(code, name, method, Tiers(tiers)), cancellationToken);
        _plans[code] = plan.Id;
    }

    private Task<RepDto> AssignAsync(string rep, string plan, SalesPeriod from, CancellationToken cancellationToken) =>
        reps.AssignPlanAsync(_reps[rep], new AssignPlanRequest(_plans[plan], from.ToString()), cancellationToken);

    private async Task DealAsync(
        string reference,
        string description,
        decimal amount,
        SalesPeriod month,
        int day,
        (string Rep, decimal Share)[] splits,
        CancellationToken cancellationToken)
    {
        var request = new CreateDealRequest(
            reference,
            description,
            amount,
            month.Start.AddDays(day - 1),
            splits.Select(s => new SplitRequest(_reps[s.Rep], s.Share)).ToList());
        var deal = await deals.CreateAsync(request, cancellationToken);
        _deals[reference] = deal.Id;
    }

    private Task<RefundResultDto> RefundAsync(string deal, decimal amount, DateOnly date, string reason, CancellationToken cancellationToken) =>
        deals.RefundAsync(_deals[deal], new RefundRequest(amount, date, reason), cancellationToken);

    private SalesPeriod Month(int offset) => SalesPeriod.Of(_current.Start.AddMonths(offset));

    private static List<TierRequest> Tiers((decimal From, decimal Rate)[] tiers) =>
        tiers.Select(t => new TierRequest(t.From, t.Rate)).ToList();
}
