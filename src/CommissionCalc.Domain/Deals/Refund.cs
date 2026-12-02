namespace CommissionCalc.Domain.Deals;

/// <summary>
/// Money returned on a deal. A refund recorded while the deal's month is still open lowers the amount commission
/// is paid on; one recorded after the month is locked creates clawbacks in the month of the refund instead.
/// </summary>
public sealed class Refund
{
    public const int ReasonMaxLength = 300;

    private Refund()
    {
    }

    internal Refund(decimal amount, DateOnly refundDate, string? reason, bool createsClawback, string recordedBy, DateTimeOffset recordedAt)
    {
        Amount = amount;
        RefundDate = refundDate;
        Reason = reason;
        CreatesClawback = createsClawback;
        RecordedBy = recordedBy;
        RecordedAt = recordedAt;
    }

    public int Id { get; private set; }

    public decimal Amount { get; private set; }

    public DateOnly RefundDate { get; private set; }

    public string? Reason { get; private set; }

    /// <summary>Whether the deal's month was locked when the refund was recorded, so commission is clawed back.</summary>
    public bool CreatesClawback { get; private set; }

    public string RecordedBy { get; private set; } = string.Empty;

    public DateTimeOffset RecordedAt { get; private set; }
}
