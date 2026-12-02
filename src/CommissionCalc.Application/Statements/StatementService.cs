using CommissionCalc.Application.Abstractions;
using CommissionCalc.Application.Common;
using CommissionCalc.Application.Plans;
using CommissionCalc.Domain.Calculation;
using CommissionCalc.Domain.Plans;
using CommissionCalc.Domain.Statements;
using Microsoft.EntityFrameworkCore;

namespace CommissionCalc.Application.Statements;

public sealed record StatementSummaryDto(
    int Id,
    string Period,
    int RepId,
    string RepCode,
    string RepName,
    string? PlanCode,
    decimal Sales,
    decimal Commission,
    decimal EffectiveRate,
    decimal ClawbackTotal,
    decimal NetPayable,
    int DealCount,
    StatementStatus Status,
    int RunNumber,
    DateTimeOffset CalculatedAt);

public sealed record StatementDto(
    int Id,
    string Period,
    int RepId,
    string RepCode,
    string RepName,
    int? PlanId,
    string? PlanCode,
    TierMethod? Method,
    decimal Sales,
    decimal Commission,
    decimal EffectiveRate,
    decimal ClawbackTotal,
    decimal NetPayable,
    string Summary,
    IReadOnlyList<StatementDealLine> Deals,
    IReadOnlyList<TierLineDto> Tiers,
    IReadOnlyList<StatementClawbackLine> Clawbacks,
    StatementStatus Status,
    int RunNumber,
    DateTimeOffset CalculatedAt,
    DateTimeOffset? FinalizedAt);

public sealed record StatementQuery(
    string? Period = null,
    int? RepId = null,
    StatementStatus? Status = null,
    int? PlanId = null,
    bool? HasClawbacks = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

/// <summary>Statements are made by a month's run and made final by its lock; they are read here.</summary>
public sealed class StatementService(IAppDbContext db)
{
    public static ValidationResult Validate(StatementQuery query) => new ValidationBuilder()
        .Month(query.Period, "period")
        .Id(query.RepId, "repId", required: false)
        .Defined(query.Status, "status")
        .Id(query.PlanId, "planId", required: false)
        .Paging(query)
        .Build();

    public async Task<PagedResult<StatementSummaryDto>> ListAsync(StatementQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var statements = db.CommissionStatements.AsNoTracking();
        if (Months.ParseOptional(query.Period) is { } period)
        {
            var start = period.Start;
            statements = statements.Where(s => s.PeriodStart == start);
        }

        if (query.RepId is { } repId)
        {
            statements = statements.Where(s => s.RepId == repId);
        }

        if (query.Status is { } status)
        {
            statements = statements.Where(s => s.Status == status);
        }

        if (query.PlanId is { } planId)
        {
            statements = statements.Where(s => s.PlanId == planId);
        }

        if (query.HasClawbacks is { } hasClawbacks)
        {
            statements = statements.Where(s => (s.ClawbackTotal != 0) == hasClawbacks);
        }

        return await statements
            .OrderByDescending(s => s.PeriodStart)
            .ThenBy(s => s.RepCode)
            .ToPagedResultAsync(query, ToSummary, cancellationToken);
    }

    public async Task<StatementDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var statement = await db.CommissionStatements.AsNoTracking().FindRequiredAsync(id, CommissionStatement.EntityName, cancellationToken);
        return new StatementDto(
            statement.Id,
            statement.Period.ToString(),
            statement.RepId,
            statement.RepCode,
            statement.RepName,
            statement.PlanId,
            statement.PlanCode,
            statement.Method,
            statement.Sales,
            statement.Commission,
            statement.EffectiveRate,
            statement.ClawbackTotal,
            statement.NetPayable,
            statement.Summary,
            statement.Deals,
            statement.Tiers.Select(TierMapping.ToDto).ToList(),
            statement.Clawbacks,
            statement.Status,
            statement.RunNumber,
            statement.CalculatedAt,
            statement.FinalizedAt);
    }

    internal static StatementSummaryDto ToSummary(CommissionStatement statement) => new(
        statement.Id,
        statement.Period.ToString(),
        statement.RepId,
        statement.RepCode,
        statement.RepName,
        statement.PlanCode,
        statement.Sales,
        statement.Commission,
        statement.EffectiveRate,
        statement.ClawbackTotal,
        statement.NetPayable,
        statement.Deals.Count,
        statement.Status,
        statement.RunNumber,
        statement.CalculatedAt);
}
