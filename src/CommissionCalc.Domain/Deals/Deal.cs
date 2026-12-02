using CommissionCalc.Domain.Auditing;
using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Reps;

namespace CommissionCalc.Domain.Deals;

public enum DealStatus
{
    Booked,
    Voided,
}

public sealed record DealDetails(string Description, decimal Amount, DateOnly CloseDate, IReadOnlyList<SplitShare> Splits);

/// <summary>
/// A won deal. Commission is paid in the month it closed, to the reps it is split between. Its own month must
/// not be locked for it to be booked, changed or voided.
/// </summary>
public sealed class Deal : AggregateRoot
{
    public const string EntityName = "Deal";
    public const int ReferenceMaxLength = 30;
    public const int DescriptionMaxLength = 200;
    public const int ReasonMaxLength = 300;

    public static readonly StatusTransitions<DealStatus> Transitions = new StatusTransitions<DealStatus>(EntityName)
        .Allow(DealStatus.Booked, DealStatus.Voided);

    private readonly List<DealSplit> _splits = [];
    private readonly List<Refund> _refunds = [];

    private Deal()
    {
    }

    public Deal(string reference, DealDetails details, IReadOnlyDictionary<int, SalesRep> reps, DateOnly today, DateTimeOffset now)
    {
        Reference = Guard.Code(reference, "Reference", ReferenceMaxLength);
        Apply(details, reps, today);
        Status = DealStatus.Booked;
        CreatedAt = now;
    }

    public string Reference { get; private set; } = string.Empty;

    public string Description { get; private set; } = string.Empty;

    public decimal Amount { get; private set; }

    public DateOnly CloseDate { get; private set; }

    public DealStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string? VoidedBy { get; private set; }

    public DateTimeOffset? VoidedAt { get; private set; }

    public string? VoidReason { get; private set; }

    public IReadOnlyList<DealSplit> Splits => _splits;

    public IReadOnlyList<Refund> Refunds => _refunds;

    public SalesPeriod Period => SalesPeriod.Of(CloseDate);

    public decimal RefundedAmount => _refunds.Sum(r => r.Amount);

    public decimal RemainingAmount => Amount - RefundedAmount;

    /// <summary>The amount commission is paid on in the deal's own month: less refunds recorded before it was locked.</summary>
    public decimal CommissionableAmount => Amount - _refunds.Where(r => !r.CreatesClawback).Sum(r => r.Amount);

    public IReadOnlyList<DealStatus> AllowedTransitions => Transitions.AllowedFrom(Status);

    /// <summary>Each rep's part of the commissionable amount, in cents, adding up to it exactly.</summary>
    public IReadOnlyList<(int RepId, decimal SharePercent, decimal Credited)> Credits()
    {
        var parts = DealSplits.Divide(CommissionableAmount, _splits.Select(s => s.SharePercent).ToList());
        return _splits.Select((s, i) => (s.RepId, s.SharePercent, parts[i])).ToList();
    }

    public void Change(DealDetails details, IReadOnlyDictionary<int, SalesRep> reps, DateOnly today)
    {
        EnsureBooked();
        if (_refunds.Count > 0)
        {
            throw new BusinessRuleException("deal_has_refunds", $"Deal {Reference} has refunds and can no longer be changed.");
        }

        Apply(details, reps, today);
    }

    public void Void(string voidedBy, string? reason, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, DealStatus.Voided);
        if (_refunds.Count > 0)
        {
            throw new BusinessRuleException("deal_has_refunds", $"Deal {Reference} has refunds and cannot be voided.");
        }

        Status = DealStatus.Voided;
        VoidedBy = Guard.Text(voidedBy, "Voided by", AuditEntry.ActorMaxLength);
        VoidedAt = now;
        VoidReason = Guard.OptionalText(reason, "Reason", ReasonMaxLength);
    }

    /// <summary>
    /// Records money returned on the deal. <paramref name="dealPeriodLocked"/> says whether the deal's month is
    /// locked, in which case the refund creates clawbacks rather than lowering the commissionable amount.
    /// </summary>
    public Refund RecordRefund(decimal amount, DateOnly refundDate, string? reason, bool dealPeriodLocked, DateOnly today, string recordedBy, DateTimeOffset now)
    {
        EnsureBooked();
        Money.Amount(amount, "The refund");
        if (amount > RemainingAmount)
        {
            throw new BusinessRuleException("refund_exceeds_deal", $"Only {Money.Format(RemainingAmount)} of deal {Reference} is left to refund.");
        }

        if (refundDate < CloseDate)
        {
            throw new BusinessRuleException("refund_before_close", $"A refund cannot be dated before the deal closed on {CloseDate:yyyy-MM-dd}.");
        }

        if (refundDate > today)
        {
            throw new BusinessRuleException("refund_in_future", "A refund cannot be dated in the future.");
        }

        var refund = new Refund(
            amount,
            refundDate,
            Guard.OptionalText(reason, "Reason", Refund.ReasonMaxLength),
            dealPeriodLocked,
            Guard.Text(recordedBy, "Recorded by", AuditEntry.ActorMaxLength),
            now);
        _refunds.Add(refund);
        return refund;
    }

    private void EnsureBooked()
    {
        if (Status != DealStatus.Booked)
        {
            throw new BusinessRuleException("deal_voided", $"Deal {Reference} is voided.");
        }
    }

    private void Apply(DealDetails details, IReadOnlyDictionary<int, SalesRep> reps, DateOnly today)
    {
        if (details.CloseDate > today)
        {
            throw new BusinessRuleException("close_date_in_future", "A deal is recorded once it has closed; the close date cannot be in the future.");
        }

        var amount = Money.Amount(details.Amount, "The deal amount");
        var shares = DealSplits.Validate(details.Splits, reps, _splits.Select(s => s.RepId).ToHashSet());
        Description = Guard.Text(details.Description, "Description", DescriptionMaxLength);
        Amount = amount;
        CloseDate = details.CloseDate;
        _splits.Clear();
        _splits.AddRange(shares.Select(s => new DealSplit(s.RepId, s.SharePercent)));
    }
}
