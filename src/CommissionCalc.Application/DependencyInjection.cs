using CommissionCalc.Application.Audit;
using CommissionCalc.Application.Clawbacks;
using CommissionCalc.Application.Deals;
using CommissionCalc.Application.Periods;
using CommissionCalc.Application.Plans;
using CommissionCalc.Application.Reps;
using CommissionCalc.Application.Statements;
using Microsoft.Extensions.DependencyInjection;

namespace CommissionCalc.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<PlanService>();
        services.AddScoped<RepService>();
        services.AddScoped<DealService>();
        services.AddScoped<PeriodService>();
        services.AddScoped<StatementService>();
        services.AddScoped<ClawbackService>();
        services.AddScoped<AuditService>();
        return services;
    }
}
