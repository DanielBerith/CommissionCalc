using CommissionCalc.Domain.Common;

namespace CommissionCalc.Domain.Periods;

public sealed record PeriodCalculated(
    int PeriodId,
    string Period,
    int RunNumber,
    int StatementCount,
    decimal TotalCommission,
    decimal TotalClawbacks,
    string CalculatedBy,
    DateTimeOffset OccurredAt) : IDomainEvent;

public sealed record PeriodLocked(
    int PeriodId,
    string Period,
    decimal TotalCommission,
    decimal TotalClawbacks,
    string LockedBy,
    DateTimeOffset OccurredAt) : IDomainEvent;
