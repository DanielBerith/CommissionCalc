using CommissionCalc.Domain.Auditing;
using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Plans;

namespace CommissionCalc.Domain.Reps;

/// <summary>A plan a rep is paid on from a month onwards, until a later assignment takes over.</summary>
public sealed class PlanAssignment
{
    private PlanAssignment()
    {
    }

    internal PlanAssignment(int planId, SalesPeriod effectiveFrom, string assignedBy, DateTimeOffset assignedAt)
    {
        PlanId = planId;
        EffectiveFromStart = effectiveFrom.Start;
        AssignedBy = assignedBy;
        AssignedAt = assignedAt;
    }

    public int PlanId { get; private set; }

    /// <summary>The first day of the first month the plan applies to.</summary>
    public DateOnly EffectiveFromStart { get; private set; }

    public SalesPeriod EffectiveFrom => SalesPeriod.Of(EffectiveFromStart);

    public string AssignedBy { get; private set; } = string.Empty;

    public DateTimeOffset AssignedAt { get; private set; }
}

public sealed class SalesRep : AggregateRoot
{
    public const string EntityName = "Sales rep";
    public const int CodeMaxLength = 20;
    public const int NameMaxLength = 100;

    private readonly List<PlanAssignment> _assignments = [];

    private SalesRep()
    {
    }

    public SalesRep(string code, string name, DateTimeOffset now)
    {
        Code = Guard.Code(code, "Code", CodeMaxLength);
        Name = Guard.Text(name, "Name", NameMaxLength);
        IsActive = true;
        CreatedAt = now;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public IReadOnlyList<PlanAssignment> Assignments => _assignments;

    public void Rename(string name) => Name = Guard.Text(name, "Name", NameMaxLength);

    /// <summary>The plan the rep is paid on in a month: the latest assignment effective by then.</summary>
    public int? PlanFor(SalesPeriod period) =>
        _assignments.Where(a => a.EffectiveFromStart <= period.Start).MaxBy(a => a.EffectiveFromStart)?.PlanId;

    /// <summary>
    /// Pays the rep on <paramref name="plan"/> from a month onwards. The month must come after the last locked
    /// one, so locked statements keep the plan they were made with. Assigning again for the same month replaces
    /// that month's assignment.
    /// </summary>
    public void AssignPlan(CommissionPlan plan, SalesPeriod effectiveFrom, SalesPeriod? lastLocked, string assignedBy, DateTimeOffset now)
    {
        plan.EnsureAssignable();
        if (lastLocked is { } locked && effectiveFrom <= locked)
        {
            throw new BusinessRuleException("assignment_in_locked_period", $"Period {locked} is locked; a new plan can take effect from {locked.Next} at the earliest.");
        }

        if (PlanFor(effectiveFrom) == plan.Id)
        {
            throw new BusinessRuleException("plan_already_assigned", $"{Code} is already on plan {plan.Code} in {effectiveFrom}.");
        }

        _assignments.RemoveAll(a => a.EffectiveFromStart == effectiveFrom.Start);
        _assignments.Add(new PlanAssignment(plan.Id, effectiveFrom, Guard.Text(assignedBy, "Assigned by", AuditEntry.ActorMaxLength), now));
        _assignments.Sort((a, b) => a.EffectiveFromStart.CompareTo(b.EffectiveFromStart));
    }

    public void Deactivate()
    {
        if (!IsActive)
        {
            throw new BusinessRuleException("rep_already_inactive", $"Sales rep {Code} is already inactive.");
        }

        IsActive = false;
    }

    public void Activate()
    {
        if (IsActive)
        {
            throw new BusinessRuleException("rep_already_active", $"Sales rep {Code} is already active.");
        }

        IsActive = true;
    }
}
