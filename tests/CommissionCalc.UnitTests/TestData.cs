using System.Reflection;
using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Deals;
using CommissionCalc.Domain.Plans;
using CommissionCalc.Domain.Reps;

namespace CommissionCalc.UnitTests;

/// <summary>Builds domain objects for tests. Today is Monday 16 March 2026.</summary>
internal static class TestData
{
    public static readonly DateOnly Today = new(2026, 3, 16);
    public static readonly DateTimeOffset Now = new(2026, 3, 16, 9, 0, 0, TimeSpan.Zero);
    public static readonly SalesPeriod March = new(2026, 3);
    public static readonly SalesPeriod February = new(2026, 2);
    public static readonly SalesPeriod January = new(2026, 1);

    public static CommissionTier[] Tiers(params (decimal From, decimal Rate)[] tiers) =>
        tiers.Select(t => new CommissionTier(t.From, t.Rate)).ToArray();

    public static CommissionPlan Draft(int id, string code, TierMethod method, params (decimal From, decimal Rate)[] tiers) =>
        WithId(new CommissionPlan(code, $"Plan {code}", method, Tiers(tiers), Now), id);

    public static CommissionPlan Active(int id, string code, TierMethod method, params (decimal From, decimal Rate)[] tiers)
    {
        var plan = Draft(id, code, method, tiers);
        plan.Activate(Now);
        return plan;
    }

    /// <summary>Marginal: 3% to 20,000, 5% to 50,000, 8% above.</summary>
    public static CommissionPlan Standard(int id = 1) => Active(id, "STD", TierMethod.Marginal, (0, 3), (20_000, 5), (50_000, 8));

    /// <summary>Retroactive: 4% below 30,000, 6% below 60,000, 9% from 60,000.</summary>
    public static CommissionPlan Senior(int id = 2) => Active(id, "SENIOR", TierMethod.Retroactive, (0, 4), (30_000, 6), (60_000, 9));

    public static SalesRep Rep(int id, CommissionPlan? plan = null, SalesPeriod? from = null)
    {
        var rep = WithId(new SalesRep($"R-{id:000}", $"Sales Rep {id:000}", Now), id);
        if (plan is not null)
        {
            rep.AssignPlan(plan, from ?? January, null, "user1", Now);
        }

        return rep;
    }

    public static Dictionary<int, SalesRep> Reps(params SalesRep[] reps) => reps.ToDictionary(r => r.Id);

    public static DealDetails Details(decimal amount, DateOnly closeDate, params (SalesRep Rep, decimal Share)[] splits) =>
        new("Deal", amount, closeDate, splits.Select(s => new SplitShare(s.Rep.Id, s.Share)).ToList());

    public static Deal Deal(int id, decimal amount, DateOnly closeDate, params (SalesRep Rep, decimal Share)[] splits) =>
        WithId(new Deal($"D-{id}", Details(amount, closeDate, splits), Reps(splits.Select(s => s.Rep).ToArray()), Today, Now), id);

    public static DateOnly Day(SalesPeriod period, int day) => period.Start.AddDays(day - 1);

    public static T WithId<T>(T entity, int id)
        where T : Entity
    {
        typeof(Entity).GetProperty(nameof(Entity.Id), BindingFlags.Public | BindingFlags.Instance)!.SetValue(entity, id);
        return entity;
    }

    public static string CodeOf(Action action) => Assert.ThrowsAny<DomainException>(action).Code;
}
