using System.Text.Json.Serialization;
using CommissionCalc.Api.Endpoints;
using CommissionCalc.Api.Http;
using CommissionCalc.Application;
using CommissionCalc.Application.Abstractions;
using CommissionCalc.Infrastructure;
using CommissionCalc.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.MapOpenApi();

app.MapPlanEndpoints();
app.MapRepEndpoints();
app.MapDealEndpoints();
app.MapPeriodEndpoints();
app.MapAuditEndpoints();

await app.Services.InitialiseDatabaseAsync();
await app.RunAsync();
