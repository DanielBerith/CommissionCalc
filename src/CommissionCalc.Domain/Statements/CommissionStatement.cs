using CommissionCalc.Domain.Calculation;
using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Plans;

namespace CommissionCalc.Domain.Statements;

public enum StatementStatus
{
    /// <summary>Made by a run of a month that is not locked; the next run replaces its figures.</summary>
    Draft,

    /// <summary>The month is locked and the statement will not change.</summary>
    Final,
}

/// <summary>What one rep earned in one month: the deals credited, the tiers reached, clawbacks and the net.</summary>
public sealed class CommissionStatement : AggregateRoot
{
    public const string EntityName = "Commission statement";
    public const int SummaryMaxLength = 1000;

    public static readonly StatusTransitions<StatementStatus> Transitions = new StatusTransitions<StatementStatus>(EntityName)
        .Allow(StatementStatus.Draft, StatementStatus.Final);

    private CommissionStatement()
    {
    }

    public CommissionStatement(RepCalculation calculation, SalesPeriod period, int runNumber, DateTimeOffset now)
    {
        PeriodStart = period.Start;
        RepId = calculation.Rep.Id;
        Status = StatementStatus.Draft;
        Apply(calculation, runNumber, now);
    }

    public DateOnly PeriodStart { get; private set; }

    public SalesPeriod Period => SalesPeriod.Of(PeriodStart);

    public int RepId { get; private set; }

    public string RepCode { get; private set; } = string.Empty;

    public string RepName { get; private set; } = string.Empty;

    public int? PlanId { get; private set; }

    public string? PlanCode { get; private set; }

    public TierMethod? Method { get; private set; }

    public decimal Sales { get; private set; }

    public decimal Commission { get; private set; }

    /// <summary>Commission as a percentage of sales; clawbacks for this month's deals use it.</summary>
    public decimal EffectiveRate { get; private set; }

    public decimal ClawbackTotal { get; private set; }

    public decimal NetPayable { get; private set; }

    public IReadOnlyList<StatementDealLine> Deals { get; private set; } = [];

    public IReadOnlyList<TierLine> Tiers { get; private set; } = [];

    public IReadOnlyList<StatementClawbackLine> Clawbacks { get; private set; } = [];

    public string Summary { get; private set; } = string.Empty;

    public StatementStatus Status { get; private set; }

    /// <summary>The run of the month that last produced the figures.</summary>
    public int RunNumber { get; private set; }

    public DateTimeOffset CalculatedAt { get; private set; }

    public DateTimeOffset? FinalizedAt { get; private set; }

    /// <summary>Replaces the figures with those of a new run. A final statement cannot change.</summary>
    public void Recalculate(RepCalculation calculation, int runNumber, DateTimeOffset now)
    {
        EnsureDraft();
        if (calculation.Rep.Id != RepId)
        {
            throw new ArgumentException("The calculation is for another rep.", nameof(calculation));
        }

        Apply(calculation, runNumber, now);
    }

    public void Finalize(DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, StatementStatus.Final);
        Status = StatementStatus.Final;
        FinalizedAt = now;
    }

    public void EnsureDraft()
    {
        if (Status != StatementStatus.Draft)
        {
            throw new BusinessRuleException("statement_final", $"The {Period} statement of {RepCode} is final.");
        }
    }

    private void Apply(RepCalculation calculation, int runNumber, DateTimeOffset now)
    {
        RepCode = calculation.Rep.Code;
        RepName = calculation.Rep.Name;
        PlanId = calculation.Plan?.Id;
        PlanCode = calculation.Plan?.Code;
        Method = calculation.Plan?.Method;
        Sales = calculation.Sales;
        Commission = calculation.Commission;
        EffectiveRate = calculation.Tiers.EffectiveRate;
        ClawbackTotal = calculation.ClawbackTotal;
        NetPayable = calculation.NetPayable;
        Deals = calculation.Deals;
        Tiers = calculation.Tiers.Lines;
        Clawbacks = calculation.Clawbacks;
        var summary = calculation.Summary;
        Summary = summary.Length > SummaryMaxLength ? summary[..(SummaryMaxLength - 3)] + "..." : summary;
        RunNumber = runNumber;
        CalculatedAt = now;
    }
}
