using CommissionCalc.Application.Abstractions;
using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Periods;
using Microsoft.EntityFrameworkCore;

namespace CommissionCalc.Application.Periods;

/// <summary>Finds the commission periods that a change to deals, refunds or plan assignments touches.</summary>
internal static class PeriodRecords
{
    public static async Task<SalesPeriod?> LastLockedAsync(this IAppDbContext db, CancellationToken cancellationToken)
    {
        var start = await db.CommissionPeriods.AsNoTracking()
            .Where(p => p.Status == PeriodStatus.Locked)
            .OrderByDescending(p => p.PeriodStart)
            .Select(p => (DateOnly?)p.PeriodStart)
            .FirstOrDefaultAsync(cancellationToken);
        return start is { } date ? SalesPeriod.Of(date) : null;
    }

    /// <summary>
    /// Makes sure a month can take a change and records that it has one: the month gets a commission period if
    /// it has none, and a calculated month is marked as needing another run.
    /// </summary>
    public static async Task<CommissionPeriod> TouchAsync(this IAppDbContext db, SalesPeriod period, DateTimeOffset now, CancellationToken cancellationToken)
    {
        CommissionPeriod.EnsureOpen(period, await db.LastLockedAsync(cancellationToken));
        var start = period.Start;
        var record = db.CommissionPeriods.Local.FirstOrDefault(p => p.PeriodStart == start)
            ?? await db.CommissionPeriods.FirstOrDefaultAsync(p => p.PeriodStart == start, cancellationToken);
        if (record is null)
        {
            record = new CommissionPeriod(period, now);
            db.CommissionPeriods.Add(record);
        }

        record.MarkChanged();
        return record;
    }

    /// <summary>Marks every calculated month from <paramref name="from"/> onwards as needing another run.</summary>
    public static async Task MarkChangedFromAsync(this IAppDbContext db, SalesPeriod from, CancellationToken cancellationToken)
    {
        var start = from.Start;
        var calculated = await db.CommissionPeriods
            .Where(p => p.PeriodStart >= start && p.Status == PeriodStatus.Calculated)
            .ToListAsync(cancellationToken);
        calculated.ForEach(p => p.MarkChanged());
    }
}
