using CommissionCalc.Application.Periods;
using CommissionCalc.Application.Statements;

namespace CommissionCalc.Api.Endpoints;

public static class PeriodEndpoints
{
    public static IEndpointRouteBuilder MapPeriodEndpoints(this IEndpointRouteBuilder app)
    {
        var periods = app.MapGroup("/api/periods").WithTags("Commission periods");

        periods.MapGet("/", ([AsParameters] PeriodQuery query, PeriodService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        periods.MapGet("/{period}", (string period, PeriodService service, CancellationToken ct) =>
            service.GetAsync(period, ct));

        periods.MapPost("/{period}/run", (string period, PeriodService service, CancellationToken ct) =>
            service.RunAsync(period, ct));

        periods.MapPost("/{period}/lock", (string period, PeriodService service, CancellationToken ct) =>
            service.LockAsync(period, ct));

        var statements = app.MapGroup("/api/statements").WithTags("Statements");

        statements.MapGet("/", ([AsParameters] StatementQuery query, StatementService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        statements.MapGet("/{id:int}", (int id, StatementService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        return app;
    }
}
