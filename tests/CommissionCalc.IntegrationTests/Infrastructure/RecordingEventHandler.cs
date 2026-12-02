using System.Collections.Concurrent;
using CommissionCalc.Application.Abstractions;
using CommissionCalc.Domain.Clawbacks;
using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Periods;

namespace CommissionCalc.IntegrationTests.Infrastructure;

/// <summary>Stands in for the future event subscribers and remembers what was dispatched.</summary>
public sealed class RecordingEventHandler :
    IDomainEventHandler<PeriodCalculated>,
    IDomainEventHandler<PeriodLocked>,
    IDomainEventHandler<ClawbackCreated>
{
    private readonly ConcurrentQueue<IDomainEvent> _events = new();

    public IReadOnlyList<T> Received<T>()
        where T : IDomainEvent =>
        _events.OfType<T>().ToList();

    public Task HandleAsync(PeriodCalculated domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    public Task HandleAsync(PeriodLocked domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    public Task HandleAsync(ClawbackCreated domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    private Task Record(IDomainEvent domainEvent)
    {
        _events.Enqueue(domainEvent);
        return Task.CompletedTask;
    }
}
