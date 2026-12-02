using CommissionCalc.Domain.Auditing;
using CommissionCalc.Domain.Clawbacks;
using CommissionCalc.Domain.Deals;
using CommissionCalc.Domain.Periods;
using CommissionCalc.Domain.Plans;
using CommissionCalc.Domain.Reps;
using CommissionCalc.Domain.Statements;
using Microsoft.EntityFrameworkCore;

namespace CommissionCalc.Application.Abstractions;

public interface IAppDbContext
{
    DbSet<CommissionPlan> CommissionPlans { get; }

    DbSet<SalesRep> SalesReps { get; }

    DbSet<Deal> Deals { get; }

    DbSet<Clawback> Clawbacks { get; }

    DbSet<CommissionPeriod> CommissionPeriods { get; }

    DbSet<CommissionStatement> CommissionStatements { get; }

    DbSet<AuditEntry> AuditEntries { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs reads and writes that must not interleave with another request's, such as running a month while a
    /// deal is booked into it. The work holds the database write lock from its first read to its commit;
    /// domain events are dispatched after the commit.
    /// </summary>
    Task<T> RunExclusiveAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken);

    /// <summary>Forgets every tracked change, so a retried operation starts from what is in the database.</summary>
    void DiscardChanges();
}
