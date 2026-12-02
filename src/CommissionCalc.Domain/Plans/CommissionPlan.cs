using CommissionCalc.Domain.Common;

namespace CommissionCalc.Domain.Plans;

public enum TierMethod
{
    /// <summary>Each part of the month's sales earns the rate of the tier it falls in, like tax bands.</summary>
    Marginal,

    /// <summary>All of the month's sales earn the rate of the highest tier reached.</summary>
    Retroactive,
}

public enum PlanStatus
{
    Draft,
    Active,
    Retired,
}

/// <summary>
/// How commission is worked out from a rep's monthly sales. A plan is set up as a draft, activated, and retired
/// when no longer offered; reps assigned to a retired plan keep it until assigned another.
/// </summary>
public sealed class CommissionPlan : AggregateRoot
{
    public const string EntityName = "Commission plan";
    public const int CodeMaxLength = 20;
    public const int NameMaxLength = 100;

    public static readonly StatusTransitions<PlanStatus> Transitions = new StatusTransitions<PlanStatus>(EntityName)
        .Allow(PlanStatus.Draft, PlanStatus.Active)
        .Allow(PlanStatus.Active, PlanStatus.Retired);

    private CommissionPlan()
    {
    }

    public CommissionPlan(string code, string name, TierMethod method, IEnumerable<CommissionTier> tiers, DateTimeOffset now)
    {
        Code = Guard.Code(code, "Code", CodeMaxLength);
        Apply(name, method, tiers);
        Status = PlanStatus.Draft;
        CreatedAt = now;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public TierMethod Method { get; private set; }

    public IReadOnlyList<CommissionTier> Tiers { get; private set; } = [];

    public PlanStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ActivatedAt { get; private set; }

    public DateTimeOffset? RetiredAt { get; private set; }

    public IReadOnlyList<PlanStatus> AllowedTransitions => Transitions.AllowedFrom(Status);

    public string Describe() => $"{Method}: {CommissionTiers.Describe(Tiers)}";

    public void Update(string name, TierMethod method, IEnumerable<CommissionTier> tiers)
    {
        if (Status != PlanStatus.Draft)
        {
            throw new BusinessRuleException("plan_not_draft", $"Plan {Code} is {Status}; only a draft can be changed, so statements already made keep their meaning.");
        }

        Apply(name, method, tiers);
    }

    public void Activate(DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, PlanStatus.Active);
        Status = PlanStatus.Active;
        ActivatedAt = now;
    }

    public void Retire(DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, PlanStatus.Retired);
        Status = PlanStatus.Retired;
        RetiredAt = now;
    }

    public void EnsureAssignable()
    {
        if (Status != PlanStatus.Active)
        {
            throw new BusinessRuleException("plan_not_active", $"Plan {Code} is {Status}; only an active plan can be assigned.");
        }
    }

    private void Apply(string name, TierMethod method, IEnumerable<CommissionTier> tiers)
    {
        if (!Enum.IsDefined(method))
        {
            throw new BusinessRuleException("invalid_method", "The tier method is not valid.");
        }

        Name = Guard.Text(name, "Name", NameMaxLength);
        Method = method;
        Tiers = CommissionTiers.Validate(tiers);
    }
}
