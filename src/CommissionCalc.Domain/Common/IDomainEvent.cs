namespace CommissionCalc.Domain.Common;

public interface IDomainEvent
{
    DateTimeOffset OccurredAt { get; }
}
