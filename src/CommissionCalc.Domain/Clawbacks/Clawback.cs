using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Deals;

namespace CommissionCalc.Domain.Clawbacks;

public sealed record ClawbackCreated(
    int ClawbackId,
    int DealId,
    int RepId,
    string Period,
    string OriginalPeriod,
    decimal Amount,
    DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>
/// Commission taken back from a rep because a deal was refunded after its month was locked. It is deducted in
/// the month of the refund, at the rate the rep earned in the deal's month.
/// </summary>
public sealed class Clawback : AggregateRoot
{
    public const string EntityName = "Clawback";

    private Clawback()
    {
    }

    public Clawback(Deal deal, Refund refund, ClawbackShare share, DateTimeOffset now)
    {
        var period = SalesPeriod.Of(refund.RefundDate);
        if (period <= deal.Period)
        {
            throw new ArgumentException("A clawback falls in a month after the deal's.", nameof(refund));
        }

        DealId = deal.Id;
        DealReference = deal.Reference;
        RefundId = refund.Id;
        RepId = share.RepId;
        PeriodStart = period.Start;
        OriginalPeriodStart = deal.Period.Start;
        SharePercent = share.SharePercent;
        RefundedCredit = share.RefundedCredit;
        RatePercent = share.RatePercent;
        Amount = Money.Amount(share.Amount, "The clawback");
        CreatedAt = now;
        var amount = Amount;
        Raise(() => new ClawbackCreated(Id, DealId, RepId, Period.ToString(), OriginalPeriod.ToString(), amount, now));
    }

    public int DealId { get; private set; }

    public string DealReference { get; private set; } = string.Empty;

    public int RefundId { get; private set; }

    public int RepId { get; private set; }

    /// <summary>The first day of the month the clawback is deducted in: the month of the refund.</summary>
    public DateOnly PeriodStart { get; private set; }

    /// <summary>The first day of the locked month the commission was paid in.</summary>
    public DateOnly OriginalPeriodStart { get; private set; }

    public SalesPeriod Period => SalesPeriod.Of(PeriodStart);

    public SalesPeriod OriginalPeriod => SalesPeriod.Of(OriginalPeriodStart);

    /// <summary>The rep's share of the deal, which is also their share of the refund.</summary>
    public decimal SharePercent { get; private set; }

    /// <summary>The part of the refund that falls to the rep.</summary>
    public decimal RefundedCredit { get; private set; }

    /// <summary>The rep's effective commission rate on the locked statement of the deal's month.</summary>
    public decimal RatePercent { get; private set; }

    public decimal Amount { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
