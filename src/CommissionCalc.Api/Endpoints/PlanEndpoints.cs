using CommissionCalc.Application.Plans;

namespace CommissionCalc.Api.Endpoints;

public static class PlanEndpoints
{
    public static IEndpointRouteBuilder MapPlanEndpoints(this IEndpointRouteBuilder app)
    {
        var plans = app.MapGroup("/api/plans").WithTags("Commission plans");

        plans.MapGet("/", ([AsParameters] PlanQuery query, PlanService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        plans.MapGet("/{id:int}", (int id, PlanService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        plans.MapPost("/", async (CreatePlanRequest request, PlanService service, CancellationToken ct) =>
        {
            var plan = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/plans/{plan.Id}", plan);
        });

        plans.MapPut("/{id:int}", (int id, UpdatePlanRequest request, PlanService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        plans.MapPost("/{id:int}/activate", (int id, PlanService service, CancellationToken ct) =>
            service.ActivateAsync(id, ct));

        plans.MapPost("/{id:int}/retire", (int id, PlanService service, CancellationToken ct) =>
            service.RetireAsync(id, ct));

        plans.MapPost("/{id:int}/copy", async (int id, CopyPlanRequest request, PlanService service, CancellationToken ct) =>
        {
            var copy = await service.CopyAsync(id, request, ct);
            return TypedResults.Created($"/api/plans/{copy.Id}", copy);
        });

        plans.MapGet("/{id:int}/calculate", (int id, [AsParameters] PlanCalculationQuery query, PlanService service, CancellationToken ct) =>
            service.CalculateAsync(id, query, ct));

        return app;
    }
}
