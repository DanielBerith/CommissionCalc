using CommissionCalc.Domain.Auditing;
using CommissionCalc.Domain.Common;

namespace CommissionCalc.Domain.Periods;

public enum PeriodStatus
{
    /// <summary>Not calculated yet; deals and refunds in it can still change.</summary>
    Open,

    /// <summary>Calculated at least once. It can be run again until it is locked.</summary>
    Calculated,

    /// <summary>Final: its statements, deals and refunds can no longer change.</summary>
    Locked,
}

/// <summary>
/// The commission run for one month. A run can be repeated as often as needed while deals settle; a change to a
/// deal or refund in a calculated month marks it as needing another run, and a month is only locked once its
/// last run is up to date, the month is over, and every earlier month with commission activity is locked.
/// </summary>
public sealed class CommissionPeriod : AggregateRoot
{
    public const string EntityName = "Commission period";

    public static readonly StatusTransitions<PeriodStatus> Transitions = new StatusTransitions<PeriodStatus>(EntityName)
        .Allow(PeriodStatus.Open, PeriodStatus.Calculated)
        .Allow(PeriodStatus.Calculated, PeriodStatus.Calculated, PeriodStatus.Locked);

    private CommissionPeriod()
    {
    }

    public CommissionPeriod(SalesPeriod period, DateTimeOffset now)
    {
        PeriodStart = period.Start;
        Status = PeriodStatus.Open;
        CreatedAt = now;
    }

    /// <summary>The first day of the month; stored so that periods compare as dates in queries.</summary>
    public DateOnly PeriodStart { get; private set; }

    public SalesPeriod Period => SalesPeriod.Of(PeriodStart);

    public PeriodStatus Status { get; private set; }

    public int RunCount { get; private set; }

    public DateTimeOffset? LastRunAt { get; private set; }

    public string? LastRunBy { get; private set; }

    /// <summary>Whether a deal, refund or plan change has touched the month since its last run.</summary>
    public bool NeedsRerun { get; private set; }

    public decimal TotalCommission { get; private set; }

    public decimal TotalClawbacks { get; private set; }

    public int StatementCount { get; private set; }

    public string? LockedBy { get; private set; }

    public DateTimeOffset? LockedAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public bool IsLocked => Status == PeriodStatus.Locked;

    public IReadOnlyList<PeriodStatus> AllowedTransitions => Transitions.AllowedFrom(Status);

    /// <summary>Checks that the month can be run: it has started and is not locked.</summary>
    public void EnsureCanRun(DateOnly today)
    {
        Transitions.EnsureCanTransition(Status, PeriodStatus.Calculated);
        if (Period.Start > today)
        {
            throw new BusinessRuleException("period_not_started", $"Period {Period} has not started yet.");
        }
    }

    /// <summary>Records a completed run. The month must have started; a locked month cannot be run again.</summary>
    public void RecordRun(int statementCount, decimal totalCommission, decimal totalClawbacks, DateOnly today, string runBy, DateTimeOffset now)
    {
        EnsureCanRun(today);
        Status = PeriodStatus.Calculated;
        RunCount++;
        NeedsRerun = false;
        StatementCount = statementCount;
        TotalCommission = totalCommission;
        TotalClawbacks = totalClawbacks;
        LastRunBy = Guard.Text(runBy, "Run by", AuditEntry.ActorMaxLength);
        LastRunAt = now;
        var runNumber = RunCount;
        Raise(() => new PeriodCalculated(Id, Period.ToString(), runNumber, statementCount, totalCommission, totalClawbacks, runBy, now));
    }

    /// <summary>Notes that the month's figures changed after its last run, so it must be run again before locking.</summary>
    public void MarkChanged()
    {
        EnsureOpenForChanges();
        if (Status == PeriodStatus.Calculated)
        {
            NeedsRerun = true;
        }
    }

    /// <summary>
    /// Refuses a change in a month that is closed: locked, or earlier than the last locked month. Months are
    /// locked in order, so every month up to <paramref name="lastLocked"/> is final.
    /// </summary>
    public static void EnsureOpen(SalesPeriod period, SalesPeriod? lastLocked)
    {
        if (lastLocked is { } locked && period <= locked)
        {
            throw new BusinessRuleException(
                "period_locked",
                period == locked
                    ? $"Period {period} is locked; deals, refunds and plans in it can no longer change."
                    : $"Period {period} comes before the locked period {locked}; deals, refunds and plans in it can no longer change.");
        }
    }

    /// <summary>Refuses a change to a deal or refund in this month once it is locked.</summary>
    public void EnsureOpenForChanges()
    {
        if (IsLocked)
        {
            throw new BusinessRuleException("period_locked", $"Period {Period} is locked; deals, refunds and plans in it can no longer change.");
        }
    }

    /// <summary>
    /// Makes the month final. <paramref name="earlierUnlocked"/> is the earliest earlier month with deals or
    /// clawbacks that is not locked yet, if any.
    /// </summary>
    public void Lock(DateOnly today, SalesPeriod? earlierUnlocked, string lockedBy, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, PeriodStatus.Locked);
        if (Period.End >= today)
        {
            throw new BusinessRuleException("period_not_ended", $"Period {Period} runs until {Period.End:yyyy-MM-dd} and can only be locked after it ends.");
        }

        if (NeedsRerun)
        {
            throw new BusinessRuleException("period_needs_rerun", $"Period {Period} changed after its last run; run it again before locking.");
        }

        if (earlierUnlocked is { } earlier)
        {
            throw new BusinessRuleException("earlier_period_unlocked", $"Period {earlier} has commission activity and must be locked before {Period}.");
        }

        Status = PeriodStatus.Locked;
        LockedBy = Guard.Text(lockedBy, "Locked by", AuditEntry.ActorMaxLength);
        LockedAt = now;
        Raise(() => new PeriodLocked(Id, Period.ToString(), TotalCommission, TotalClawbacks, lockedBy, now));
    }
}
