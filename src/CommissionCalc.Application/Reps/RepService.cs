using CommissionCalc.Application.Abstractions;
using CommissionCalc.Application.Common;
using CommissionCalc.Application.Periods;
using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Plans;
using CommissionCalc.Domain.Reps;
using Microsoft.EntityFrameworkCore;

namespace CommissionCalc.Application.Reps;

/// <summary>
/// Sales reps and the plans they are paid on. A plan is assigned from a month onwards; the plan, the current-plan
/// filter and the counts all follow the month the request is made in.
/// </summary>
public sealed class RepService(IAppDbContext db, TimeProvider timeProvider, ICurrentUser currentUser)
{
    public static ValidationResult Validate(CreateRepRequest request) => new ValidationBuilder()
        .Code(request.Code, "code", SalesRep.CodeMaxLength)
        .Required(request.Name, "name", SalesRep.NameMaxLength)
        .Build();

    public static ValidationResult Validate(RenameRepRequest request) => new ValidationBuilder()
        .Required(request.Name, "name", SalesRep.NameMaxLength)
        .Build();

    public static ValidationResult Validate(AssignPlanRequest request) => new ValidationBuilder()
        .Id(request.PlanId, "planId")
        .Month(request.EffectiveFrom, "effectiveFrom", required: true)
        .Build();

    public static ValidationResult Validate(RepQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Id(query.PlanId, "planId", required: false)
        .Must(query.PlanId is null || query.HasPlan is not false, "hasPlan", "Cannot be false together with planId.")
        .Paging(query)
        .Build();

    public async Task<PagedResult<RepDto>> ListAsync(RepQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var start = CurrentPeriod.Start;
        var reps = db.SalesReps.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            reps = reps.Where(r =>
                EF.Functions.Like(r.Code, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(r.Name, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.IsActive is { } isActive)
        {
            reps = reps.Where(r => r.IsActive == isActive);
        }

        if (query.HasPlan is { } hasPlan)
        {
            reps = reps.Where(r => r.Assignments.Any(a => a.EffectiveFromStart <= start) == hasPlan);
        }

        if (query.PlanId is { } planId)
        {
            reps = reps.Where(r => r.Assignments
                .Where(a => a.EffectiveFromStart <= start)
                .OrderByDescending(a => a.EffectiveFromStart)
                .Select(a => (int?)a.PlanId)
                .FirstOrDefault() == planId);
        }

        var page = await reps.OrderBy(r => r.Code).ToPagedResultAsync(query, cancellationToken);
        var plans = await PlanCodesAsync(cancellationToken);
        return new PagedResult<RepDto>(page.Items.Select(r => ToDto(r, plans)).ToList(), page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<RepDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var rep = await db.SalesReps.AsNoTracking().FindRequiredAsync(id, SalesRep.EntityName, cancellationToken);
        return await ToDtoAsync(rep, cancellationToken);
    }

    public async Task<RepDto> CreateAsync(CreateRepRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var rep = new SalesRep(request.Code!, request.Name!, timeProvider.GetUtcNow());
        if (await db.SalesReps.AnyAsync(r => r.Code == rep.Code, cancellationToken))
        {
            throw new ConflictException($"Sales rep code {rep.Code} is already in use.");
        }

        db.SalesReps.Add(rep);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(rep, cancellationToken);
    }

    public async Task<RepDto> RenameAsync(int id, RenameRepRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var rep = await db.SalesReps.FindRequiredAsync(id, SalesRep.EntityName, cancellationToken);
        rep.Rename(request.Name!);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(rep, cancellationToken);
    }

    /// <summary>A rep who has left keeps their deals and statements but cannot be credited with new deals.</summary>
    public async Task<RepDto> DeactivateAsync(int id, CancellationToken cancellationToken)
    {
        var rep = await db.SalesReps.FindRequiredAsync(id, SalesRep.EntityName, cancellationToken);
        rep.Deactivate();
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(rep, cancellationToken);
    }

    public async Task<RepDto> ActivateAsync(int id, CancellationToken cancellationToken)
    {
        var rep = await db.SalesReps.FindRequiredAsync(id, SalesRep.EntityName, cancellationToken);
        rep.Activate();
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(rep, cancellationToken);
    }

    /// <summary>
    /// Pays the rep on a plan from a month onwards. Calculated months from then on are marked as needing another
    /// run; locked months keep the plan they were calculated with.
    /// </summary>
    public async Task<RepDto> AssignPlanAsync(int id, AssignPlanRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var effectiveFrom = Months.Parse(request.EffectiveFrom, "effectiveFrom");
        var rep = await db.RunExclusiveAsync(
            async () =>
            {
                var rep = await db.SalesReps.FindRequiredAsync(id, SalesRep.EntityName, cancellationToken);
                var plan = await db.CommissionPlans.AsNoTracking().FindRequiredAsync(request.PlanId!.Value, CommissionPlan.EntityName, cancellationToken);
                rep.AssignPlan(plan, effectiveFrom, await db.LastLockedAsync(cancellationToken), currentUser.Name, timeProvider.GetUtcNow());
                await db.MarkChangedFromAsync(effectiveFrom, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                return rep;
            },
            cancellationToken);
        return await ToDtoAsync(rep, cancellationToken);
    }

    private SalesPeriod CurrentPeriod => SalesPeriod.Of(timeProvider.Today());

    private Task<Dictionary<int, string>> PlanCodesAsync(CancellationToken cancellationToken) =>
        db.CommissionPlans.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, cancellationToken);

    private async Task<RepDto> ToDtoAsync(SalesRep rep, CancellationToken cancellationToken) =>
        ToDto(rep, await PlanCodesAsync(cancellationToken));

    private RepDto ToDto(SalesRep rep, IReadOnlyDictionary<int, string> plans)
    {
        var current = rep.PlanFor(CurrentPeriod);
        return new RepDto(
            rep.Id,
            rep.Code,
            rep.Name,
            rep.IsActive,
            current,
            current is { } planId ? plans.GetValueOrDefault(planId) : null,
            rep.Assignments
                .Select(a => new PlanAssignmentDto(a.EffectiveFrom.ToString(), a.PlanId, plans.GetValueOrDefault(a.PlanId) ?? string.Empty, a.AssignedBy, a.AssignedAt))
                .ToList(),
            rep.CreatedAt);
    }
}
