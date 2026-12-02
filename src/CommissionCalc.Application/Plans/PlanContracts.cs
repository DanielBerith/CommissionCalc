using CommissionCalc.Application.Common;
using CommissionCalc.Domain.Plans;

namespace CommissionCalc.Application.Plans;

/// <summary>A tier as shown: the sales it covers, from <see cref="From"/> up to <see cref="To"/> (open-ended when empty).</summary>
public sealed record TierDto(decimal From, decimal? To, decimal RatePercent);

public sealed record PlanDto(
    int Id,
    string Code,
    string Name,
    TierMethod Method,
    IReadOnlyList<TierDto> Tiers,
    string Description,
    PlanStatus Status,
    IReadOnlyList<PlanStatus> AllowedTransitions,
    int RepsOnPlan,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset? RetiredAt);

public sealed record TierLineDto(decimal From, decimal? To, decimal RatePercent, decimal Amount, decimal Commission);

public sealed record PlanCalculationDto(
    int PlanId,
    string PlanCode,
    TierMethod Method,
    decimal Sales,
    decimal Commission,
    decimal EffectiveRate,
    IReadOnlyList<TierLineDto> Lines);

public sealed record TierRequest(decimal? From, decimal? RatePercent);

public sealed record CreatePlanRequest(string? Code, string? Name, TierMethod? Method, IReadOnlyList<TierRequest>? Tiers);

public sealed record UpdatePlanRequest(string? Name, TierMethod? Method, IReadOnlyList<TierRequest>? Tiers);

public sealed record CopyPlanRequest(string? Code, string? Name);

public sealed record PlanQuery(
    string? Search = null,
    PlanStatus? Status = null,
    TierMethod? Method = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

public sealed record PlanCalculationQuery(decimal? Sales = null);

public static class TierMapping
{
    public static IReadOnlyList<TierDto> ToDtos(IReadOnlyList<CommissionTier> tiers) =>
        tiers.Select((t, i) => new TierDto(t.From, i + 1 < tiers.Count ? tiers[i + 1].From : null, t.RatePercent)).ToList();

    public static TierLineDto ToDto(TierLine line) => new(line.From, line.To, line.RatePercent, line.Amount, line.Commission);
}
