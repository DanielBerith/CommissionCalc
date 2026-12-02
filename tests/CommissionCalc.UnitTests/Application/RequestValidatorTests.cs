using CommissionCalc.Application.Audit;
using CommissionCalc.Application.Clawbacks;
using CommissionCalc.Application.Common;
using CommissionCalc.Application.Deals;
using CommissionCalc.Application.Periods;
using CommissionCalc.Application.Plans;
using CommissionCalc.Application.Reps;
using CommissionCalc.Application.Statements;
using CommissionCalc.Domain.Plans;
using static CommissionCalc.UnitTests.TestData;

namespace CommissionCalc.UnitTests.Application;

public class RequestValidatorTests
{
    private static readonly IReadOnlyList<TierRequest> GoodTiers = [new(0, 3), new(20_000, 5)];
    private static readonly IReadOnlyList<SplitRequest> GoodSplits = [new(1, 60), new(2, 40)];

    private static string[] Errors(ValidationResult result, string field) =>
        result.Errors.TryGetValue(field, out var errors) ? errors : [];

    [Fact]
    public void A_complete_plan_request_is_valid() =>
        Assert.True(PlanService.Validate(new CreatePlanRequest("STD", "Standard", TierMethod.Marginal, GoodTiers)).IsValid);

    [Fact]
    public void A_plan_request_names_each_missing_or_wrong_field()
    {
        var result = PlanService.Validate(new CreatePlanRequest("STD 1", " ", (TierMethod)9, [new(null, 3), new(-1, 101), new(10, 2.555m)]));

        Assert.Equal(["Can only contain letters, digits and dashes."], Errors(result, "code"));
        Assert.Equal(["Required."], Errors(result, "name"));
        Assert.Equal(["Must be one of: Marginal, Retroactive."], Errors(result, "method"));
        Assert.Equal(["Required."], Errors(result, "tiers[0].from"));
        Assert.Equal(["Must be at least 0."], Errors(result, "tiers[1].from"));
        Assert.Equal(["Must be at most 100."], Errors(result, "tiers[1].ratePercent"));
        Assert.Equal(["Can have at most 2 decimals."], Errors(result, "tiers[2].ratePercent"));
    }

    [Fact]
    public void A_plan_needs_tiers_and_at_most_ten()
    {
        Assert.Equal(["Required."], Errors(PlanService.Validate(new UpdatePlanRequest("X", TierMethod.Marginal, null)), "tiers"));
        Assert.Equal(["Required."], Errors(PlanService.Validate(new UpdatePlanRequest("X", TierMethod.Marginal, [])), "tiers"));
        var eleven = Enumerable.Range(0, 11).Select(i => new TierRequest(i * 1000, i)).ToList();
        Assert.Equal(["Can have at most 10 items."], Errors(PlanService.Validate(new UpdatePlanRequest("X", TierMethod.Marginal, eleven)), "tiers"));
        Assert.Equal(["Required."], Errors(PlanService.Validate(new UpdatePlanRequest("X", null, GoodTiers)), "method"));
    }

    [Fact]
    public void A_plan_calculation_needs_sales_of_zero_or_more()
    {
        Assert.Equal(["Required."], Errors(PlanService.Validate(new PlanCalculationQuery()), "sales"));
        Assert.Equal(["Must be at least 0."], Errors(PlanService.Validate(new PlanCalculationQuery(-1)), "sales"));
        Assert.True(PlanService.Validate(new PlanCalculationQuery(0)).IsValid);
    }

    [Fact]
    public void A_copy_needs_a_new_code_but_may_keep_the_name()
    {
        Assert.True(PlanService.Validate(new CopyPlanRequest("STD-2", null)).IsValid);
        Assert.Equal(["Required."], Errors(PlanService.Validate(new CopyPlanRequest(null, "X")), "code"));
    }

    [Fact]
    public void Rep_requests_check_code_name_plan_and_month()
    {
        Assert.True(RepService.Validate(new CreateRepRequest("R-001", "Sales Rep 001")).IsValid);
        Assert.Equal(["Must be at most 100 characters."], Errors(RepService.Validate(new RenameRepRequest(new string('x', 101))), "name"));
        var assign = RepService.Validate(new AssignPlanRequest(0, "2026-3"));
        Assert.Equal(["Must be a positive number."], Errors(assign, "planId"));
        Assert.Equal([Months.FormatMessage], Errors(assign, "effectiveFrom"));
        Assert.Equal(["Required."], Errors(RepService.Validate(new AssignPlanRequest(1, null)), "effectiveFrom"));
    }

    [Fact]
    public void A_rep_query_cannot_ask_for_a_plan_and_for_no_plan()
    {
        Assert.Equal(["Cannot be false together with planId."], Errors(RepService.Validate(new RepQuery(PlanId: 1, HasPlan: false)), "hasPlan"));
        Assert.True(RepService.Validate(new RepQuery(PlanId: 1, HasPlan: true)).IsValid);
    }

    [Fact]
    public void A_complete_deal_request_is_valid() =>
        Assert.True(DealService.Validate(new CreateDealRequest("D-1", "Deal", 1_000m, Today, GoodSplits)).IsValid);

    [Fact]
    public void A_deal_request_names_each_missing_or_wrong_field()
    {
        var result = DealService.Validate(new CreateDealRequest(null, null, 0.001m, new DateOnly(1999, 1, 1), [new(null, 0), null!, new(-2, 100.5m)]));

        Assert.Equal(["Required."], Errors(result, "reference"));
        Assert.Equal(["Required."], Errors(result, "description"));
        Assert.Equal(["Can have at most 2 decimals."], Errors(result, "amount"));
        Assert.Equal(["Must be between 2000-01-01 and 2100-12-31."], Errors(result, "closeDate"));
        Assert.Equal(["Required."], Errors(result, "splits[0].repId"));
        Assert.Equal(["Must be greater than 0."], Errors(result, "splits[0].sharePercent"));
        Assert.Equal(["Required."], Errors(result, "splits[1]"));
        Assert.Equal(["Must be a positive number."], Errors(result, "splits[2].repId"));
        Assert.Equal(["Must be at most 100."], Errors(result, "splits[2].sharePercent"));
    }

    [Fact]
    public void A_deal_is_split_between_one_and_five_reps()
    {
        Assert.Equal(["Required."], Errors(DealService.Validate(new UpdateDealRequest("D", 1m, Today, [])), "splits"));
        var six = Enumerable.Range(1, 6).Select(i => new SplitRequest(i, 10)).ToList();
        Assert.Equal(["Can have at most 5 items."], Errors(DealService.Validate(new UpdateDealRequest("D", 1m, Today, six)), "splits"));
    }

    [Fact]
    public void Refund_and_void_requests_are_checked()
    {
        var refund = DealService.Validate(new RefundRequest(null, null, new string('x', 301)));

        Assert.Equal(["Required."], Errors(refund, "amount"));
        Assert.Equal(["Required."], Errors(refund, "refundDate"));
        Assert.Equal(["Must be at most 300 characters."], Errors(refund, "reason"));
        Assert.Equal(["Must be greater than 0."], Errors(DealService.Validate(new RefundRequest(-5, Today, null)), "amount"));
        Assert.True(DealService.Validate(new VoidDealRequest(null)).IsValid);
        Assert.False(DealService.Validate(new VoidDealRequest(new string('x', 301))).IsValid);
    }

    [Fact]
    public void Deal_queries_check_their_filters()
    {
        var result = DealService.Validate(new DealQuery(RepId: 0, Period: "03-2026", ClosedFrom: Today, ClosedTo: Today.AddDays(-1), Status: (CommissionCalc.Domain.Deals.DealStatus)5, PageSize: 101));

        Assert.Equal(["repId", "period", "closedTo", "status", "pageSize"], result.Errors.Keys);
        Assert.Equal(["Must be on or after closedFrom."], Errors(result, "closedTo"));
    }

    [Fact]
    public void Period_statement_and_clawback_queries_check_months()
    {
        Assert.Equal(["Must be between 2000 and 2100."], Errors(PeriodService.Validate(new PeriodQuery(Year: 1999)), "year"));
        Assert.Equal([Months.FormatMessage], Errors(StatementService.Validate(new StatementQuery(Period: "2026-00")), "period"));
        var clawbacks = ClawbackService.Validate(new ClawbackQuery(Period: "x", OriginalPeriod: "2026-13", DealId: -1));
        Assert.Equal(["dealId", "period", "originalPeriod"], clawbacks.Errors.Keys);
        Assert.True(ClawbackService.Validate(new ClawbackQuery(RepId: 1, Period: "2026-03", OriginalPeriod: "2026-01")).IsValid);
    }

    [Fact]
    public void Plan_queries_check_status_and_method()
    {
        var result = PlanService.Validate(new PlanQuery(Search: new string('x', 101), Status: (PlanStatus)8, Method: (TierMethod)8, Page: 0));

        Assert.Equal(["search", "status", "method", "page"], result.Errors.Keys);
    }

    [Fact]
    public void Months_in_routes_are_read_or_reported_as_field_errors()
    {
        Assert.Equal(March, Months.Parse("2026-03", "period"));
        var exception = Assert.Throws<RequestValidationException>(() => Months.Parse("2026-3", "period"));
        Assert.Equal([Months.FormatMessage], exception.Errors["period"]);
        Assert.Null(Months.ParseOptional("nope"));
        Assert.Null(Months.ParseOptional(null));
    }

    [Fact]
    public void Audit_queries_keep_their_date_range_in_order() =>
        Assert.Equal(["Must be on or after from."], Errors(AuditService.Validate(new AuditQuery(From: Today, To: Today.AddDays(-1))), "to"));
}
