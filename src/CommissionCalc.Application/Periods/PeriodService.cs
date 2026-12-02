using CommissionCalc.Application.Abstractions;
using CommissionCalc.Application.Common;
using CommissionCalc.Application.Statements;
using CommissionCalc.Domain.Calculation;
using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Deals;
using CommissionCalc.Domain.Periods;
using CommissionCalc.Domain.Statements;
using Microsoft.EntityFrameworkCore;

namespace CommissionCalc.Application.Periods;

/// <summary>
/// The monthly commission run. A month can be run as often as needed, each run replacing the draft statements,
/// until it is locked. Runs and locks hold the database write lock, so no deal or refund can change the month
/// between reading its figures and saving them.
/// </summary>
public sealed class PeriodService(IAppDbContext db, TimeProvider timeProvider, ICurrentUser currentUser)
{
    public const int FirstYear = SalesPeriod.FirstYear;
    public const int LastYear = SalesPeriod.LastYear;

    public static ValidationResult Validate(PeriodQuery query) => new ValidationBuilder()
        .Defined(query.Status, "status")
        .Range(query.Year, "year", FirstYear, LastYear)
        .Paging(query)
        .Build();

    public async Task<PagedResult<PeriodDto>> ListAsync(PeriodQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var periods = db.CommissionPeriods.AsNoTracking();
        if (query.Status is { } status)
        {
            periods = periods.Where(p => p.Status == status);
        }

        if (query.Year is { } year)
        {
            var (from, to) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 1));
            periods = periods.Where(p => p.PeriodStart >= from && p.PeriodStart <= to);
        }

        if (query.NeedsRerun is { } needsRerun)
        {
            periods = periods.Where(p => p.NeedsRerun == needsRerun);
        }

        var page = await periods.OrderByDescending(p => p.PeriodStart).ToPagedResultAsync(query, cancellationToken);
        var activity = await ActivityAsync(page.Items.Select(p => p.Period).ToList(), cancellationToken);
        return new PagedResult<PeriodDto>(
            page.Items.Select(p => ToDto(p, activity.GetValueOrDefault(p.PeriodStart))).ToList(),
            page.Page,
            page.PageSize,
            page.TotalCount);
    }

    public async Task<PeriodDto> GetAsync(string period, CancellationToken cancellationToken)
    {
        var record = await FindAsync(Months.Parse(period, "period"), tracked: false, cancellationToken);
        return await ToDtoAsync(record, cancellationToken);
    }

    /// <summary>
    /// Calculates the month and writes a draft statement per rep: new reps get one, recalculated reps have theirs
    /// replaced, and reps no longer in the month have theirs removed. The first run of a month creates it.
    /// </summary>
    public async Task<PeriodRunDto> RunAsync(string period, CancellationToken cancellationToken)
    {
        var month = Months.Parse(period, "period");
        var (record, created, recalculated, removed, statements) = await db.RunExclusiveAsync(
            async () =>
            {
                var now = timeProvider.GetUtcNow();
                var (start, end) = (month.Start, month.End);
                var record = await db.CommissionPeriods.FirstOrDefaultAsync(p => p.PeriodStart == start, cancellationToken);
                if (record is null)
                {
                    CommissionPeriod.EnsureOpen(month, await db.LastLockedAsync(cancellationToken));
                    record = new CommissionPeriod(month, now);
                    db.CommissionPeriods.Add(record);
                }

                record.EnsureCanRun(timeProvider.Today());
                var reps = await db.SalesReps.AsNoTracking().ToListAsync(cancellationToken);
                var plans = await db.CommissionPlans.AsNoTracking().ToDictionaryAsync(p => p.Id, cancellationToken);
                var deals = await db.Deals.AsNoTracking()
                    .Where(d => d.Status == DealStatus.Booked && d.CloseDate >= start && d.CloseDate <= end)
                    .ToListAsync(cancellationToken);
                var clawbacks = await db.Clawbacks.AsNoTracking().Where(c => c.PeriodStart == start).ToListAsync(cancellationToken);
                var calculation = CommissionCalculator.Calculate(month, reps, plans, deals, clawbacks);

                record.RecordRun(calculation.Reps.Count, calculation.TotalCommission, calculation.TotalClawbacks, timeProvider.Today(), currentUser.Name, now);
                var existing = await db.CommissionStatements.Where(s => s.PeriodStart == start).ToDictionaryAsync(s => s.RepId, cancellationToken);
                var (created, recalculated) = (0, 0);
                var statements = new List<CommissionStatement>();
                foreach (var rep in calculation.Reps)
                {
                    if (existing.Remove(rep.Rep.Id, out var statement))
                    {
                        statement.Recalculate(rep, record.RunCount, now);
                        recalculated++;
                    }
                    else
                    {
                        statement = new CommissionStatement(rep, month, record.RunCount, now);
                        db.CommissionStatements.Add(statement);
                        created++;
                    }

                    statements.Add(statement);
                }

                foreach (var stale in existing.Values)
                {
                    stale.EnsureDraft();
                    db.CommissionStatements.Remove(stale);
                }

                await db.SaveChangesAsync(cancellationToken);
                return (record, created, recalculated, existing.Count, statements);
            },
            cancellationToken);

        return new PeriodRunDto(
            await ToDtoAsync(record, cancellationToken),
            created,
            recalculated,
            removed,
            statements.OrderBy(s => s.RepCode, StringComparer.Ordinal).Select(StatementService.ToSummary).ToList());
    }

    /// <summary>
    /// Makes the month final: its statements become final and its deals, refunds and plan assignments can no
    /// longer change. Later refunds on its deals create clawbacks instead.
    /// </summary>
    public async Task<PeriodDto> LockAsync(string period, CancellationToken cancellationToken)
    {
        var month = Months.Parse(period, "period");
        var record = await db.RunExclusiveAsync(
            async () =>
            {
                var now = timeProvider.GetUtcNow();
                var record = await FindAsync(month, tracked: true, cancellationToken);
                var start = month.Start;
                var earlier = await db.CommissionPeriods.AsNoTracking()
                    .Where(p => p.PeriodStart < start && p.Status != PeriodStatus.Locked)
                    .OrderBy(p => p.PeriodStart)
                    .Select(p => (DateOnly?)p.PeriodStart)
                    .FirstOrDefaultAsync(cancellationToken);
                record.Lock(timeProvider.Today(), earlier is { } date ? SalesPeriod.Of(date) : null, currentUser.Name, now);
                var statements = await db.CommissionStatements.Where(s => s.PeriodStart == start).ToListAsync(cancellationToken);
                statements.ForEach(s => s.Finalize(now));
                await db.SaveChangesAsync(cancellationToken);
                return record;
            },
            cancellationToken);
        return await ToDtoAsync(record, cancellationToken);
    }

    private async Task<CommissionPeriod> FindAsync(SalesPeriod month, bool tracked, CancellationToken cancellationToken)
    {
        var start = month.Start;
        var periods = tracked ? db.CommissionPeriods : db.CommissionPeriods.AsNoTracking();
        return await periods.FirstOrDefaultAsync(p => p.PeriodStart == start, cancellationToken)
            ?? throw new NotFoundException(CommissionPeriod.EntityName, month.ToString());
    }

    /// <summary>The booked deals and clawbacks in each month, counted now rather than at the last run.</summary>
    private async Task<Dictionary<DateOnly, Activity>> ActivityAsync(IReadOnlyList<SalesPeriod> months, CancellationToken cancellationToken)
    {
        if (months.Count == 0)
        {
            return [];
        }

        var (from, to) = (months.Min().Start, months.Max().End);
        var deals = await db.Deals.AsNoTracking()
            .Where(d => d.Status == DealStatus.Booked && d.CloseDate >= from && d.CloseDate <= to)
            .Select(d => new { d.CloseDate, d.Amount })
            .ToListAsync(cancellationToken);
        var clawbacks = await db.Clawbacks.AsNoTracking()
            .Where(c => c.PeriodStart >= from && c.PeriodStart <= to)
            .Select(c => c.PeriodStart)
            .ToListAsync(cancellationToken);
        return months.ToDictionary(
            m => m.Start,
            m => new Activity(
                deals.Count(d => m.Contains(d.CloseDate)),
                deals.Where(d => m.Contains(d.CloseDate)).Sum(d => d.Amount),
                clawbacks.Count(c => c == m.Start)));
    }

    private async Task<PeriodDto> ToDtoAsync(CommissionPeriod record, CancellationToken cancellationToken)
    {
        var activity = await ActivityAsync([record.Period], cancellationToken);
        return ToDto(record, activity[record.PeriodStart]);
    }

    private static PeriodDto ToDto(CommissionPeriod record, Activity? activity) => new(
        record.Period.ToString(),
        record.Status,
        record.AllowedTransitions,
        record.NeedsRerun,
        record.RunCount,
        record.LastRunAt,
        record.LastRunBy,
        record.StatementCount,
        record.TotalCommission,
        record.TotalClawbacks,
        record.TotalCommission - record.TotalClawbacks,
        activity?.DealCount ?? 0,
        activity?.DealAmount ?? 0,
        activity?.ClawbackCount ?? 0,
        record.LockedBy,
        record.LockedAt,
        record.CreatedAt);

    private sealed record Activity(int DealCount, decimal DealAmount, int ClawbackCount);
}
