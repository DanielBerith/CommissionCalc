using CommissionCalc.Application.Common;
using CommissionCalc.Application.Statements;
using CommissionCalc.Domain.Periods;

namespace CommissionCalc.Application.Periods;

public sealed record PeriodDto(
    string Period,
    PeriodStatus Status,
    IReadOnlyList<PeriodStatus> AllowedTransitions,
    bool NeedsRerun,
    int RunCount,
    DateTimeOffset? LastRunAt,
    string? LastRunBy,
    int StatementCount,
    decimal TotalCommission,
    decimal TotalClawbacks,
    decimal TotalNetPayable,
    int DealCount,
    decimal DealAmount,
    int ClawbackCount,
    string? LockedBy,
    DateTimeOffset? LockedAt,
    DateTimeOffset CreatedAt);

/// <summary>The outcome of a run: the month and its statements, and how many were new, recalculated or removed.</summary>
public sealed record PeriodRunDto(
    PeriodDto Period,
    int StatementsCreated,
    int StatementsRecalculated,
    int StatementsRemoved,
    IReadOnlyList<StatementSummaryDto> Statements);

public sealed record PeriodQuery(
    PeriodStatus? Status = null,
    int? Year = null,
    bool? NeedsRerun = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;
