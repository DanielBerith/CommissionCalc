using CommissionCalc.Application.Abstractions;
using CommissionCalc.Application.Common;
using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Plans;
using Microsoft.EntityFrameworkCore;

namespace CommissionCalc.Application.Plans;

/// <summary>
/// Commission plans are set up as drafts, activated to be assigned to reps, and retired when no longer offered.
/// An active plan cannot change, so a statement always matches the plan it names; copy it to make a new version.
/// </summary>
public sealed class PlanService(IAppDbContext db, TimeProvider timeProvider)
{
    public static ValidationResult Validate(CreatePlanRequest request) => new ValidationBuilder()
        .Code(request.Code, "code", CommissionPlan.CodeMaxLength)
        .Required(request.Name, "name", CommissionPlan.NameMaxLength)
        .Required(request.Method, "method")
        .Defined(request.Method, "method")
        .Tiers(request.Tiers)
        .Build();

    public static ValidationResult Validate(UpdatePlanRequest request) => new ValidationBuilder()
        .Required(request.Name, "name", CommissionPlan.NameMaxLength)
        .Required(request.Method, "method")
        .Defined(request.Method, "method")
        .Tiers(request.Tiers)
        .Build();

    public static ValidationResult Validate(CopyPlanRequest request) => new ValidationBuilder()
        .Code(request.Code, "code", CommissionPlan.CodeMaxLength)
        .Optional(request.Name, "name", CommissionPlan.NameMaxLength)
        .Build();

    public static ValidationResult Validate(PlanQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Defined(query.Status, "status")
        .Defined(query.Method, "method")
        .Paging(query)
        .Build();

    public static ValidationResult Validate(PlanCalculationQuery query) => new ValidationBuilder()
        .Required(query.Sales, "sales")
        .Decimal(query.Sales, "sales", 0, Money.MaxAmount, Money.Decimals, allowMinimum: true)
        .Build();

    public async Task<PagedResult<PlanDto>> ListAsync(PlanQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var plans = db.CommissionPlans.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            plans = plans.Where(p =>
                EF.Functions.Like(p.Code, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(p.Name, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.Status is { } status)
        {
            plans = plans.Where(p => p.Status == status);
        }

        if (query.Method is { } method)
        {
            plans = plans.Where(p => p.Method == method);
        }

        var page = await plans.OrderBy(p => p.Status).ThenBy(p => p.Code).ToPagedResultAsync(query, cancellationToken);
        var counts = await RepCountsAsync(cancellationToken);
        return new PagedResult<PlanDto>(
            page.Items.Select(p => ToDto(p, counts.GetValueOrDefault(p.Id))).ToList(),
            page.Page,
            page.PageSize,
            page.TotalCount);
    }

    public async Task<PlanDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var plan = await db.CommissionPlans.AsNoTracking().FindRequiredAsync(id, CommissionPlan.EntityName, cancellationToken);
        return await ToDtoAsync(plan, cancellationToken);
    }

    public async Task<PlanDto> CreateAsync(CreatePlanRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var plan = new CommissionPlan(request.Code!, request.Name!, request.Method!.Value, ToTiers(request.Tiers!), timeProvider.GetUtcNow());
        await EnsureCodeFreeAsync(plan.Code, cancellationToken);
        db.CommissionPlans.Add(plan);
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(plan, 0);
    }

    public async Task<PlanDto> UpdateAsync(int id, UpdatePlanRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var plan = await db.CommissionPlans.FindRequiredAsync(id, CommissionPlan.EntityName, cancellationToken);
        plan.Update(request.Name!, request.Method!.Value, ToTiers(request.Tiers!));
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(plan, cancellationToken);
    }

    public async Task<PlanDto> ActivateAsync(int id, CancellationToken cancellationToken)
    {
        var plan = await db.CommissionPlans.FindRequiredAsync(id, CommissionPlan.EntityName, cancellationToken);
        plan.Activate(timeProvider.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(plan, cancellationToken);
    }

    /// <summary>Stops the plan being assigned. Reps already on it keep it until they are assigned another.</summary>
    public async Task<PlanDto> RetireAsync(int id, CancellationToken cancellationToken)
    {
        var plan = await db.CommissionPlans.FindRequiredAsync(id, CommissionPlan.EntityName, cancellationToken);
        plan.Retire(timeProvider.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(plan, cancellationToken);
    }

    /// <summary>Starts a new draft with the same method and tiers, to prepare a changed version of a plan.</summary>
    public async Task<PlanDto> CopyAsync(int id, CopyPlanRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var source = await db.CommissionPlans.AsNoTracking().FindRequiredAsync(id, CommissionPlan.EntityName, cancellationToken);
        var copy = new CommissionPlan(
            request.Code!,
            string.IsNullOrWhiteSpace(request.Name) ? source.Name : request.Name,
            source.Method,
            source.Tiers,
            timeProvider.GetUtcNow());
        await EnsureCodeFreeAsync(copy.Code, cancellationToken);
        db.CommissionPlans.Add(copy);
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(copy, 0);
    }

    /// <summary>Shows what the plan pays on an amount of monthly sales, tier by tier. Nothing is saved.</summary>
    public async Task<PlanCalculationDto> CalculateAsync(int id, PlanCalculationQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var plan = await db.CommissionPlans.AsNoTracking().FindRequiredAsync(id, CommissionPlan.EntityName, cancellationToken);
        var result = TierCalculator.Calculate(query.Sales!.Value, plan.Method, plan.Tiers);
        return new PlanCalculationDto(
            plan.Id,
            plan.Code,
            plan.Method,
            result.Sales,
            result.Commission,
            result.EffectiveRate,
            result.Lines.Select(TierMapping.ToDto).ToList());
    }

    internal static IReadOnlyList<CommissionTier> ToTiers(IReadOnlyList<TierRequest> tiers) =>
        tiers.Select(t => new CommissionTier(t.From!.Value, t.RatePercent!.Value)).ToList();

    private async Task EnsureCodeFreeAsync(string code, CancellationToken cancellationToken)
    {
        if (await db.CommissionPlans.AnyAsync(p => p.Code == code, cancellationToken))
        {
            throw new ConflictException($"Plan code {code} is already in use.");
        }
    }

    /// <summary>How many reps are paid on each plan this month.</summary>
    private async Task<Dictionary<int, int>> RepCountsAsync(CancellationToken cancellationToken)
    {
        var current = SalesPeriod.Of(timeProvider.Today());
        var reps = await db.SalesReps.AsNoTracking().ToListAsync(cancellationToken);
        return reps
            .Select(r => r.PlanFor(current))
            .OfType<int>()
            .GroupBy(id => id)
            .ToDictionary(g => g.Key, g => g.Count());
    }

    private async Task<PlanDto> ToDtoAsync(CommissionPlan plan, CancellationToken cancellationToken)
    {
        var counts = await RepCountsAsync(cancellationToken);
        return ToDto(plan, counts.GetValueOrDefault(plan.Id));
    }

    private static PlanDto ToDto(CommissionPlan plan, int repsOnPlan) => new(
        plan.Id,
        plan.Code,
        plan.Name,
        plan.Method,
        TierMapping.ToDtos(plan.Tiers),
        plan.Describe(),
        plan.Status,
        plan.AllowedTransitions,
        repsOnPlan,
        plan.CreatedAt,
        plan.ActivatedAt,
        plan.RetiredAt);
}

internal static class PlanValidation
{
    public static ValidationBuilder Tiers(this ValidationBuilder builder, IReadOnlyList<TierRequest>? tiers)
    {
        if (tiers is null || tiers.Count == 0)
        {
            return builder.AddError("tiers", "Required.");
        }

        builder.Must(tiers.Count <= CommissionTiers.MaxTiers, "tiers", $"Can have at most {CommissionTiers.MaxTiers} items.");
        for (var i = 0; i < tiers.Count && i < CommissionTiers.MaxTiers; i++)
        {
            var tier = tiers[i];
            if (tier is null)
            {
                builder.AddError($"tiers[{i}]", "Required.");
                continue;
            }

            builder
                .Required(tier.From, $"tiers[{i}].from")
                .Decimal(tier.From, $"tiers[{i}].from", 0, Money.MaxAmount, Money.Decimals, allowMinimum: true)
                .Percentage(tier.RatePercent, $"tiers[{i}].ratePercent", allowZero: true);
        }

        return builder;
    }
}
