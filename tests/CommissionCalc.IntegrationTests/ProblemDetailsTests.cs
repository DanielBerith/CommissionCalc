using System.Net;
using System.Text;
using CommissionCalc.IntegrationTests.Infrastructure;

namespace CommissionCalc.IntegrationTests;

public class ProblemDetailsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.Api().Client;

    [Theory]
    [InlineData("/api/plans/99999")]
    [InlineData("/api/reps/99999")]
    [InlineData("/api/deals/99999")]
    [InlineData("/api/clawbacks/99999")]
    [InlineData("/api/statements/99999")]
    [InlineData("/api/periods/2030-01")]
    public async Task Unknown_records_are_not_found(string url)
    {
        var problem = await (await _client.GetAsync(url)).ProblemAsync(HttpStatusCode.NotFound);

        Assert.EndsWith("was not found.", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/api/deals", "{\"reference\":")]
    [InlineData("/api/plans", "[1,2]")]
    [InlineData("/api/plans", "{\"code\":\"X\",\"name\":\"X\",\"method\":\"Flat\",\"tiers\":[]}")]
    [InlineData("/api/deals", "{\"amount\":\"lots\"}")]
    public async Task Unreadable_bodies_are_bad_requests(string url, string body)
    {
        var response = await _client.PostAsync(url, new StringContent(body, Encoding.UTF8, "application/json"));

        await response.ProblemAsync(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("/api/deals?repId=abc")]
    [InlineData("/api/periods?status=Closed")]
    [InlineData("/api/statements?hasClawbacks=maybe")]
    [InlineData("/api/deals?closedFrom=2026-13-01")]
    [InlineData("/api/audit?action=Moved")]
    public async Task Unreadable_query_values_are_bad_requests(string url) =>
        await (await _client.GetAsync(url)).ProblemAsync(HttpStatusCode.BadRequest);

    [Theory]
    [InlineData("/api/deals?pageSize=0", "pageSize")]
    [InlineData("/api/statements?page=0", "page")]
    [InlineData("/api/clawbacks?pageSize=101", "pageSize")]
    [InlineData("/api/periods?year=2101", "year")]
    [InlineData("/api/statements?period=2026", "period")]
    [InlineData("/api/audit?from=2026-03-10&to=2026-03-01", "to")]
    public async Task Out_of_range_filters_name_their_field(string url, string field)
    {
        var problem = await (await _client.GetAsync(url)).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.NotEmpty(problem.FieldErrors(field));
    }

    [Fact]
    public async Task Broken_rules_carry_a_code_and_a_message()
    {
        var response = await _client.PostAsync("/api/periods/2099-01/run", null);

        var problem = await response.ProblemAsync(HttpStatusCode.UnprocessableEntity);
        Assert.Equal(("period_not_started", "A business rule was broken."), (problem.Code(), problem.GetProperty("title").GetString()));
        Assert.Equal("Period 2099-01 has not started yet.", problem.GetProperty("detail").GetString());
    }
}
