using System.Globalization;
using CommissionCalc.Domain.Clawbacks;
using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Deals;
using CommissionCalc.Domain.Plans;
using CommissionCalc.Domain.Reps;

namespace CommissionCalc.Domain.Calculation;

/// <summary>A deal on a statement: the rep's share of what commission is paid on.</summary>
public sealed record StatementDealLine(
    int DealId,
    string Reference,
    DateOnly CloseDate,
    decimal DealAmount,
    decimal CommissionableAmount,
    decimal SharePercent,
    decimal Credited);

/// <summary>A clawback deducted on a statement, for a deal refunded after its month was locked.</summary>
public sealed record StatementClawbackLine(
    int ClawbackId,
    int DealId,
    string DealReference,
    string OriginalPeriod,
    decimal RefundedCredit,
    decimal RatePercent,
    decimal Amount);

/// <summary>One rep's figures for a month. A rep without a plan earns nothing but still has clawbacks deducted.</summary>
public sealed record RepCalculation(
    SalesRep Rep,
    CommissionPlan? Plan,
    IReadOnlyList<StatementDealLine> Deals,
    TierResult Tiers,
    IReadOnlyList<StatementClawbackLine> Clawbacks)
{
    public decimal Sales => Tiers.Sales;

    public decimal Commission => Tiers.Commission;

    public decimal ClawbackTotal => Clawbacks.Sum(c => c.Amount);

    /// <summary>Commission less clawbacks. Negative when the rep gives back more than they earned this month.</summary>
    public decimal NetPayable => Commission - ClawbackTotal;

    public string Summary => StatementText.Summarize(this);
}

public sealed record PeriodCalculation(SalesPeriod Period, IReadOnlyList<RepCalculation> Reps)
{
    public decimal TotalSales => Reps.Sum(r => r.Sales);

    public decimal TotalCommission => Reps.Sum(r => r.Commission);

    public decimal TotalClawbacks => Reps.Sum(r => r.ClawbackTotal);

    public decimal TotalNetPayable => Reps.Sum(r => r.NetPayable);
}

/// <summary>
/// Works out a month's commission for every rep. A rep gets a statement when they are credited with a deal
/// closed in the month, have a clawback in it, or are active with a plan for it.
/// </summary>
public static class CommissionCalculator
{
    public static PeriodCalculation Calculate(
        SalesPeriod period,
        IReadOnlyCollection<SalesRep> reps,
        IReadOnlyDictionary<int, CommissionPlan> plans,
        IReadOnlyCollection<Deal> deals,
        IReadOnlyCollection<Clawback> clawbacks)
    {
        var dealLines = deals
            .Where(d => d.Status == DealStatus.Booked && d.Period == period)
            .OrderBy(d => d.CloseDate)
            .ThenBy(d => d.Reference, StringComparer.Ordinal)
            .SelectMany(d => d.Credits().Select(c => (c.RepId, Line: new StatementDealLine(
                d.Id, d.Reference, d.CloseDate, d.Amount, d.CommissionableAmount, c.SharePercent, c.Credited))))
            .ToLookup(x => x.RepId, x => x.Line);
        var clawbackLines = clawbacks
            .Where(c => c.Period == period)
            .OrderBy(c => c.OriginalPeriodStart)
            .ThenBy(c => c.DealReference, StringComparer.Ordinal)
            .ToLookup(c => c.RepId, c => new StatementClawbackLine(
                c.Id, c.DealId, c.DealReference, c.OriginalPeriod.ToString(), c.RefundedCredit, c.RatePercent, c.Amount));

        var included = reps
            .Where(r => dealLines.Contains(r.Id) || clawbackLines.Contains(r.Id) || (r.IsActive && r.PlanFor(period) is not null))
            .OrderBy(r => r.Code, StringComparer.Ordinal)
            .ToList();
        var withoutPlan = included.Where(r => dealLines.Contains(r.Id) && r.PlanFor(period) is null).Select(r => r.Code).ToList();
        if (withoutPlan.Count > 0)
        {
            throw new BusinessRuleException(
                "rep_without_plan",
                $"{string.Join(", ", withoutPlan)} {(withoutPlan.Count == 1 ? "has" : "have")} deals in {period} but no commission plan for it; assign a plan first.");
        }

        var results = included.Select(rep =>
        {
            var plan = rep.PlanFor(period) is { } planId
                ? plans.GetValueOrDefault(planId) ?? throw new InvalidOperationException($"Plan {planId} was not loaded.")
                : null;
            var lines = dealLines[rep.Id].ToList();
            var sales = lines.Sum(l => l.Credited);
            var tiers = plan is null ? new TierResult(sales, 0, []) : TierCalculator.Calculate(sales, plan.Method, plan.Tiers);
            return new RepCalculation(rep, plan, lines, tiers, clawbackLines[rep.Id].ToList());
        });
        return new PeriodCalculation(period, results.ToList());
    }
}

/// <summary>Explains a rep's figures in one paragraph, as shown on the statement.</summary>
public static class StatementText
{
    public static string Summarize(RepCalculation calculation)
    {
        var deals = calculation.Deals.Count;
        var parts = new List<string>
        {
            string.Create(CultureInfo.InvariantCulture, $"Sales {Money.Format(calculation.Sales)} from {deals} {(deals == 1 ? "deal" : "deals")}"),
        };

        if (calculation.Plan is { } plan)
        {
            var earned = calculation.Tiers.Lines.Where(l => l.Amount > 0).Select(l => $"{Money.Percent(l.RatePercent)} on {Money.Format(l.Amount)}").ToList();
            parts.Add(earned.Count == 0
                ? $"plan {plan.Code} ({plan.Method}): no commission"
                : $"plan {plan.Code} ({plan.Method}): {string.Join(" + ", earned)} = {Money.Format(calculation.Commission)}");
        }
        else
        {
            parts.Add("no commission plan this month");
        }

        if (calculation.Clawbacks.Count > 0)
        {
            parts.Add($"less clawbacks of {Money.Format(calculation.ClawbackTotal)} for {string.Join(", ", calculation.Clawbacks.Select(c => c.DealReference).Distinct())}");
        }

        parts.Add($"net {Money.Format(calculation.NetPayable)}");
        return string.Join("; ", parts) + ".";
    }
}
