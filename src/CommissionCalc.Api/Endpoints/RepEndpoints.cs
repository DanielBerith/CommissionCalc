using CommissionCalc.Application.Reps;

namespace CommissionCalc.Api.Endpoints;

public static class RepEndpoints
{
    public static IEndpointRouteBuilder MapRepEndpoints(this IEndpointRouteBuilder app)
    {
        var reps = app.MapGroup("/api/reps").WithTags("Sales reps");

        reps.MapGet("/", ([AsParameters] RepQuery query, RepService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        reps.MapGet("/{id:int}", (int id, RepService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        reps.MapPost("/", async (CreateRepRequest request, RepService service, CancellationToken ct) =>
        {
            var rep = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/reps/{rep.Id}", rep);
        });

        reps.MapPut("/{id:int}", (int id, RenameRepRequest request, RepService service, CancellationToken ct) =>
            service.RenameAsync(id, request, ct));

        reps.MapPost("/{id:int}/deactivate", (int id, RepService service, CancellationToken ct) =>
            service.DeactivateAsync(id, ct));

        reps.MapPost("/{id:int}/activate", (int id, RepService service, CancellationToken ct) =>
            service.ActivateAsync(id, ct));

        reps.MapPost("/{id:int}/plan", (int id, AssignPlanRequest request, RepService service, CancellationToken ct) =>
            service.AssignPlanAsync(id, request, ct));

        return app;
    }
}
