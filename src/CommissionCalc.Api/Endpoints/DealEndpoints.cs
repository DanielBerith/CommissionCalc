using CommissionCalc.Application.Clawbacks;
using CommissionCalc.Application.Deals;

namespace CommissionCalc.Api.Endpoints;

public static class DealEndpoints
{
    public static IEndpointRouteBuilder MapDealEndpoints(this IEndpointRouteBuilder app)
    {
        var deals = app.MapGroup("/api/deals").WithTags("Deals");

        deals.MapGet("/", ([AsParameters] DealQuery query, DealService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        deals.MapGet("/{id:int}", (int id, DealService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        deals.MapPost("/", async (CreateDealRequest request, DealService service, CancellationToken ct) =>
        {
            var deal = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/deals/{deal.Id}", deal);
        });

        deals.MapPut("/{id:int}", (int id, UpdateDealRequest request, DealService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        deals.MapPost("/{id:int}/void", (int id, VoidDealRequest? request, DealService service, CancellationToken ct) =>
            service.VoidAsync(id, request, ct));

        deals.MapPost("/{id:int}/refunds", async (int id, RefundRequest request, DealService service, CancellationToken ct) =>
        {
            var result = await service.RefundAsync(id, request, ct);
            return TypedResults.Created($"/api/deals/{id}", result);
        });

        var clawbacks = app.MapGroup("/api/clawbacks").WithTags("Clawbacks");

        clawbacks.MapGet("/", ([AsParameters] ClawbackQuery query, ClawbackService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        clawbacks.MapGet("/{id:int}", (int id, ClawbackService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        return app;
    }
}
