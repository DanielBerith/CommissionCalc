using CommissionCalc.Application.Clawbacks;
using CommissionCalc.Application.Common;
using CommissionCalc.Domain.Deals;

namespace CommissionCalc.Application.Deals;

public sealed record DealSplitDto(int RepId, string RepCode, string RepName, decimal SharePercent, decimal Credited);

public sealed record RefundDto(
    int Id,
    decimal Amount,
    DateOnly RefundDate,
    string? Reason,
    bool CreatesClawback,
    string RecordedBy,
    DateTimeOffset RecordedAt);

public sealed record DealDto(
    int Id,
    string Reference,
    string Description,
    decimal Amount,
    DateOnly CloseDate,
    string Period,
    DealStatus Status,
    IReadOnlyList<DealStatus> AllowedTransitions,
    decimal RefundedAmount,
    decimal CommissionableAmount,
    decimal RemainingAmount,
    IReadOnlyList<DealSplitDto> Splits,
    IReadOnlyList<RefundDto> Refunds,
    string? VoidedBy,
    DateTimeOffset? VoidedAt,
    string? VoidReason,
    DateTimeOffset CreatedAt);

/// <summary>A recorded refund, with the clawbacks it created and a sentence on how it was treated.</summary>
public sealed record RefundResultDto(DealDto Deal, RefundDto Refund, IReadOnlyList<ClawbackDto> Clawbacks, string Outcome);

public sealed record SplitRequest(int? RepId, decimal? SharePercent);

public sealed record CreateDealRequest(string? Reference, string? Description, decimal? Amount, DateOnly? CloseDate, IReadOnlyList<SplitRequest>? Splits);

public sealed record UpdateDealRequest(string? Description, decimal? Amount, DateOnly? CloseDate, IReadOnlyList<SplitRequest>? Splits);

public sealed record VoidDealRequest(string? Reason);

public sealed record RefundRequest(decimal? Amount, DateOnly? RefundDate, string? Reason);

public sealed record DealQuery(
    string? Search = null,
    int? RepId = null,
    string? Period = null,
    DateOnly? ClosedFrom = null,
    DateOnly? ClosedTo = null,
    DealStatus? Status = null,
    bool? HasRefunds = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;
