using CommissionCalc.Application.Common;

namespace CommissionCalc.Application.Reps;

public sealed record PlanAssignmentDto(string EffectiveFrom, int PlanId, string PlanCode, string AssignedBy, DateTimeOffset AssignedAt);

public sealed record RepDto(
    int Id,
    string Code,
    string Name,
    bool IsActive,
    int? CurrentPlanId,
    string? CurrentPlanCode,
    IReadOnlyList<PlanAssignmentDto> Assignments,
    DateTimeOffset CreatedAt);

public sealed record CreateRepRequest(string? Code, string? Name);

public sealed record RenameRepRequest(string? Name);

public sealed record AssignPlanRequest(int? PlanId, string? EffectiveFrom);

public sealed record RepQuery(
    string? Search = null,
    bool? IsActive = null,
    int? PlanId = null,
    bool? HasPlan = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;
