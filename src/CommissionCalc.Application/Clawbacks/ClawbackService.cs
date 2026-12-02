using CommissionCalc.Application.Abstractions;
using CommissionCalc.Application.Common;
using CommissionCalc.Domain.Clawbacks;
using CommissionCalc.Domain.Reps;
using Microsoft.EntityFrameworkCore;

namespace CommissionCalc.Application.Clawbacks;

public sealed record ClawbackDto(
    int Id,
    int DealId,
    string DealReference,
    int RefundId,
    int RepId,
    string RepCode,
    string Period,
    string OriginalPeriod,
    decimal SharePercent,
    decimal RefundedCredit,
    decimal RatePercent,
    decimal Amount,
    DateTimeOffset CreatedAt);

public sealed record ClawbackQuery(
    int? RepId = null,
    int? DealId = null,
    string? Period = null,
    string? OriginalPeriod = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

/// <summary>Clawbacks are created by refunds on deals in locked months; they are read here.</summary>
public sealed class ClawbackService(IAppDbContext db)
{
    public static ValidationResult Validate(ClawbackQuery query) => new ValidationBuilder()
        .Id(query.RepId, "repId", required: false)
        .Id(query.DealId, "dealId", required: false)
        .Month(query.Period, "period")
        .Month(query.OriginalPeriod, "originalPeriod")
        .Paging(query)
        .Build();

    public async Task<PagedResult<ClawbackDto>> ListAsync(ClawbackQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var clawbacks = db.Clawbacks.AsNoTracking();
        if (query.RepId is { } repId)
        {
            clawbacks = clawbacks.Where(c => c.RepId == repId);
        }

        if (query.DealId is { } dealId)
        {
            clawbacks = clawbacks.Where(c => c.DealId == dealId);
        }

        if (Months.ParseOptional(query.Period) is { } period)
        {
            var start = period.Start;
            clawbacks = clawbacks.Where(c => c.PeriodStart == start);
        }

        if (Months.ParseOptional(query.OriginalPeriod) is { } original)
        {
            var start = original.Start;
            clawbacks = clawbacks.Where(c => c.OriginalPeriodStart == start);
        }

        var page = await clawbacks
            .OrderByDescending(c => c.PeriodStart)
            .ThenBy(c => c.DealReference)
            .ThenBy(c => c.Id)
            .ToPagedResultAsync(query, cancellationToken);
        var reps = await RepsAsync(page.Items.Select(c => c.RepId), cancellationToken);
        return new PagedResult<ClawbackDto>(page.Items.Select(c => ToDto(c, reps)).ToList(), page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<ClawbackDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var clawback = await db.Clawbacks.AsNoTracking().FindRequiredAsync(id, Clawback.EntityName, cancellationToken);
        return ToDto(clawback, await RepsAsync([clawback.RepId], cancellationToken));
    }

    internal static ClawbackDto ToDto(Clawback clawback, IReadOnlyDictionary<int, SalesRep> reps) => new(
        clawback.Id,
        clawback.DealId,
        clawback.DealReference,
        clawback.RefundId,
        clawback.RepId,
        reps.GetValueOrDefault(clawback.RepId)?.Code ?? string.Empty,
        clawback.Period.ToString(),
        clawback.OriginalPeriod.ToString(),
        clawback.SharePercent,
        clawback.RefundedCredit,
        clawback.RatePercent,
        clawback.Amount,
        clawback.CreatedAt);

    private async Task<Dictionary<int, SalesRep>> RepsAsync(IEnumerable<int> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().ToList();
        return await db.SalesReps.AsNoTracking().Where(r => wanted.Contains(r.Id)).ToDictionaryAsync(r => r.Id, cancellationToken);
    }
}
