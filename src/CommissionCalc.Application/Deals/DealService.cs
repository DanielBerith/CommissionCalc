using CommissionCalc.Application.Abstractions;
using CommissionCalc.Application.Clawbacks;
using CommissionCalc.Application.Common;
using CommissionCalc.Application.Periods;
using CommissionCalc.Domain.Clawbacks;
using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Deals;
using CommissionCalc.Domain.Reps;
using Microsoft.EntityFrameworkCore;

namespace CommissionCalc.Application.Deals;

/// <summary>
/// Won deals and their refunds. Every change runs under the database write lock, so it cannot slip between a
/// month's run and its lock: a change to a calculated month marks it as needing another run, and a change to a
/// locked month is refused.
/// </summary>
public sealed class DealService(IAppDbContext db, TimeProvider timeProvider, ICurrentUser currentUser)
{
    public static ValidationResult Validate(CreateDealRequest request) => new ValidationBuilder()
        .Code(request.Reference, "reference", Deal.ReferenceMaxLength)
        .Details(request.Description, request.Amount, request.CloseDate, request.Splits)
        .Build();

    public static ValidationResult Validate(UpdateDealRequest request) => new ValidationBuilder()
        .Details(request.Description, request.Amount, request.CloseDate, request.Splits)
        .Build();

    public static ValidationResult Validate(VoidDealRequest request) => new ValidationBuilder()
        .Optional(request.Reason, "reason", Deal.ReasonMaxLength)
        .Build();

    public static ValidationResult Validate(RefundRequest request) => new ValidationBuilder()
        .Amount(request.Amount, "amount")
        .Required(request.RefundDate, "refundDate")
        .Date(request.RefundDate, "refundDate")
        .Optional(request.Reason, "reason", Refund.ReasonMaxLength)
        .Build();

    public static ValidationResult Validate(DealQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Id(query.RepId, "repId", required: false)
        .Month(query.Period, "period")
        .Date(query.ClosedFrom, "closedFrom")
        .Date(query.ClosedTo, "closedTo")
        .DateRange(query.ClosedFrom, query.ClosedTo, "closedTo", "closedFrom")
        .Defined(query.Status, "status")
        .Paging(query)
        .Build();

    public async Task<PagedResult<DealDto>> ListAsync(DealQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var deals = db.Deals.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            deals = deals.Where(d =>
                EF.Functions.Like(d.Reference, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(d.Description, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.RepId is { } repId)
        {
            deals = deals.Where(d => d.Splits.Any(s => s.RepId == repId));
        }

        if (Months.ParseOptional(query.Period) is { } period)
        {
            var (start, end) = (period.Start, period.End);
            deals = deals.Where(d => d.CloseDate >= start && d.CloseDate <= end);
        }

        if (query.ClosedFrom is { } from)
        {
            deals = deals.Where(d => d.CloseDate >= from);
        }

        if (query.ClosedTo is { } to)
        {
            deals = deals.Where(d => d.CloseDate <= to);
        }

        if (query.Status is { } status)
        {
            deals = deals.Where(d => d.Status == status);
        }

        if (query.HasRefunds is { } hasRefunds)
        {
            deals = deals.Where(d => d.Refunds.Any() == hasRefunds);
        }

        var page = await deals.OrderByDescending(d => d.CloseDate).ThenBy(d => d.Reference).ToPagedResultAsync(query, cancellationToken);
        var reps = await RepsAsync(page.Items.SelectMany(d => d.Splits.Select(s => s.RepId)), cancellationToken);
        return new PagedResult<DealDto>(page.Items.Select(d => ToDto(d, reps)).ToList(), page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<DealDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var deal = await db.Deals.AsNoTracking().FindRequiredAsync(id, Deal.EntityName, cancellationToken);
        return await ToDtoAsync(deal, cancellationToken);
    }

    public async Task<DealDto> CreateAsync(CreateDealRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var deal = await db.RunExclusiveAsync(
            async () =>
            {
                var details = ToDetails(request.Description, request.Amount, request.CloseDate, request.Splits);
                var reps = await RepsAsync(details.Splits.Select(s => s.RepId), cancellationToken);
                var deal = new Deal(request.Reference!, details, reps, timeProvider.Today(), timeProvider.GetUtcNow());
                if (await db.Deals.AnyAsync(d => d.Reference == deal.Reference, cancellationToken))
                {
                    throw new ConflictException($"Deal reference {deal.Reference} is already in use.");
                }

                await db.TouchAsync(deal.Period, timeProvider.GetUtcNow(), cancellationToken);
                db.Deals.Add(deal);
                await db.SaveChangesAsync(cancellationToken);
                return deal;
            },
            cancellationToken);
        return await ToDtoAsync(deal, cancellationToken);
    }

    /// <summary>Changes a deal without refunds. Moving it to another month touches both months.</summary>
    public async Task<DealDto> UpdateAsync(int id, UpdateDealRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var deal = await db.RunExclusiveAsync(
            async () =>
            {
                var deal = await db.Deals.FindRequiredAsync(id, Deal.EntityName, cancellationToken);
                var details = ToDetails(request.Description, request.Amount, request.CloseDate, request.Splits);
                var reps = await RepsAsync(details.Splits.Select(s => s.RepId), cancellationToken);
                await db.TouchAsync(deal.Period, timeProvider.GetUtcNow(), cancellationToken);
                deal.Change(details, reps, timeProvider.Today());
                await db.TouchAsync(deal.Period, timeProvider.GetUtcNow(), cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                return deal;
            },
            cancellationToken);
        return await ToDtoAsync(deal, cancellationToken);
    }

    public async Task<DealDto> VoidAsync(int id, VoidDealRequest? request, CancellationToken cancellationToken)
    {
        request ??= new VoidDealRequest(null);
        Validate(request).ThrowIfInvalid();

        var deal = await db.RunExclusiveAsync(
            async () =>
            {
                var deal = await db.Deals.FindRequiredAsync(id, Deal.EntityName, cancellationToken);
                await db.TouchAsync(deal.Period, timeProvider.GetUtcNow(), cancellationToken);
                deal.Void(currentUser.Name, request.Reason, timeProvider.GetUtcNow());
                await db.SaveChangesAsync(cancellationToken);
                return deal;
            },
            cancellationToken);
        return await ToDtoAsync(deal, cancellationToken);
    }

    /// <summary>
    /// Records money returned on a deal. While the deal's month is not locked the refund lowers the amount
    /// commission is paid on there. Once it is locked, each rep in the split has a clawback in the month of the
    /// refund, at the effective rate on their locked statement.
    /// </summary>
    public async Task<RefundResultDto> RefundAsync(int id, RefundRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var (deal, refund, clawbacks) = await db.RunExclusiveAsync(
            async () =>
            {
                var now = timeProvider.GetUtcNow();
                var deal = await db.Deals.FindRequiredAsync(id, Deal.EntityName, cancellationToken);
                var lastLocked = await db.LastLockedAsync(cancellationToken);
                var dealPeriodLocked = lastLocked is { } locked && deal.Period <= locked;
                var refund = deal.RecordRefund(
                    request.Amount!.Value,
                    request.RefundDate!.Value,
                    request.Reason,
                    dealPeriodLocked,
                    timeProvider.Today(),
                    currentUser.Name,
                    now);
                if (!dealPeriodLocked)
                {
                    await db.TouchAsync(deal.Period, now, cancellationToken);
                    await db.SaveChangesAsync(cancellationToken);
                    return (deal, refund, new List<Clawback>());
                }

                await db.TouchAsync(SalesPeriod.Of(refund.RefundDate), now, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                var rates = await EffectiveRatesAsync(deal, cancellationToken);
                var clawbacks = ClawbackCalculator.Calculate(deal, refund.Amount, rates)
                    .Select(share => new Clawback(deal, refund, share, now))
                    .ToList();
                db.Clawbacks.AddRange(clawbacks);
                await db.SaveChangesAsync(cancellationToken);
                return (deal, refund, clawbacks);
            },
            cancellationToken);

        var reps = await RepsAsync(deal.Splits.Select(s => s.RepId), cancellationToken);
        return new RefundResultDto(
            ToDto(deal, reps),
            ToDto(refund),
            clawbacks.Select(c => ClawbackService.ToDto(c, reps)).ToList(),
            RefundOutcome.Describe(deal, refund, clawbacks, reps));
    }

    private async Task<Dictionary<int, decimal>> EffectiveRatesAsync(Deal deal, CancellationToken cancellationToken)
    {
        var start = deal.Period.Start;
        var repIds = deal.Splits.Select(s => s.RepId).ToList();
        return await db.CommissionStatements.AsNoTracking()
            .Where(s => s.PeriodStart == start && repIds.Contains(s.RepId))
            .ToDictionaryAsync(s => s.RepId, s => s.EffectiveRate, cancellationToken);
    }

    private static DealDetails ToDetails(string? description, decimal? amount, DateOnly? closeDate, IReadOnlyList<SplitRequest>? splits) => new(
        description!,
        amount!.Value,
        closeDate!.Value,
        splits!.Select(s => new SplitShare(s.RepId!.Value, s.SharePercent!.Value)).ToList());

    private async Task<Dictionary<int, SalesRep>> RepsAsync(IEnumerable<int> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().ToList();
        return await db.SalesReps.AsNoTracking().Where(r => wanted.Contains(r.Id)).ToDictionaryAsync(r => r.Id, cancellationToken);
    }

    private async Task<DealDto> ToDtoAsync(Deal deal, CancellationToken cancellationToken) =>
        ToDto(deal, await RepsAsync(deal.Splits.Select(s => s.RepId), cancellationToken));

    internal static DealDto ToDto(Deal deal, IReadOnlyDictionary<int, SalesRep> reps)
    {
        var credits = deal.Credits();
        return new DealDto(
            deal.Id,
            deal.Reference,
            deal.Description,
            deal.Amount,
            deal.CloseDate,
            deal.Period.ToString(),
            deal.Status,
            deal.AllowedTransitions,
            deal.RefundedAmount,
            deal.CommissionableAmount,
            deal.RemainingAmount,
            credits.Select(c => new DealSplitDto(
                c.RepId,
                reps.GetValueOrDefault(c.RepId)?.Code ?? string.Empty,
                reps.GetValueOrDefault(c.RepId)?.Name ?? string.Empty,
                c.SharePercent,
                c.Credited)).ToList(),
            deal.Refunds.OrderBy(r => r.RefundDate).ThenBy(r => r.Id).Select(ToDto).ToList(),
            deal.VoidedBy,
            deal.VoidedAt,
            deal.VoidReason,
            deal.CreatedAt);
    }

    private static RefundDto ToDto(Refund refund) => new(
        refund.Id,
        refund.Amount,
        refund.RefundDate,
        refund.Reason,
        refund.CreatesClawback,
        refund.RecordedBy,
        refund.RecordedAt);
}

internal static class DealValidation
{
    public static ValidationBuilder Details(
        this ValidationBuilder builder,
        string? description,
        decimal? amount,
        DateOnly? closeDate,
        IReadOnlyList<SplitRequest>? splits)
    {
        builder
            .Required(description, "description", Deal.DescriptionMaxLength)
            .Amount(amount, "amount")
            .Required(closeDate, "closeDate")
            .Date(closeDate, "closeDate");
        if (splits is null || splits.Count == 0)
        {
            return builder.AddError("splits", "Required.");
        }

        builder.Must(splits.Count <= DealSplits.MaxReps, "splits", $"Can have at most {DealSplits.MaxReps} items.");
        for (var i = 0; i < splits.Count && i < DealSplits.MaxReps; i++)
        {
            if (splits[i] is not { } split)
            {
                builder.AddError($"splits[{i}]", "Required.");
                continue;
            }

            builder
                .Id(split.RepId, $"splits[{i}].repId")
                .Percentage(split.SharePercent, $"splits[{i}].sharePercent", allowZero: false);
        }

        return builder;
    }
}
