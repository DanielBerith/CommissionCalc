using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Plans;
using static CommissionCalc.UnitTests.TestData;

namespace CommissionCalc.UnitTests.Domain;

public class CommissionTiersTests
{
    [Fact]
    public void Valid_tiers_are_kept_in_their_order()
    {
        var tiers = CommissionTiers.Validate(Tiers((0, 3), (20_000, 5), (50_000, 8)));

        Assert.Equal([0m, 20_000m, 50_000m], tiers.Select(t => t.From));
    }

    [Fact]
    public void A_plan_has_between_one_and_ten_tiers()
    {
        Assert.Equal("invalid_tiers", CodeOf(() => CommissionTiers.Validate([])));
        var eleven = Enumerable.Range(0, 11).Select(i => new CommissionTier(i * 1000m, i));

        Assert.Equal("invalid_tiers", CodeOf(() => CommissionTiers.Validate(eleven)));
    }

    [Fact]
    public void The_first_tier_starts_at_zero() =>
        Assert.Equal("first_tier_not_zero", CodeOf(() => CommissionTiers.Validate(Tiers((1000, 3)))));

    [Fact]
    public void Each_tier_starts_above_the_one_before()
    {
        var exception = Assert.Throws<BusinessRuleException>(() => CommissionTiers.Validate(Tiers((0, 3), (20_000, 5), (20_000, 8))));

        Assert.Equal("tiers_not_ascending", exception.Code);
        Assert.Equal("Tier 3 starts at 20,000.00, which is not above tier 2's start of 20,000.00.", exception.Message);
    }

    [Fact]
    public void A_higher_tier_cannot_pay_a_lower_rate()
    {
        var exception = Assert.Throws<BusinessRuleException>(() => CommissionTiers.Validate(Tiers((0, 5), (10_000, 4.5m))));

        Assert.Equal("tier_rate_lower", exception.Code);
        Assert.Equal("Tier 2's rate of 4.5% is lower than tier 1's rate of 5%; higher sales cannot earn a lower rate.", exception.Message);
    }

    [Fact]
    public void Equal_rates_in_consecutive_tiers_are_allowed() =>
        Assert.Equal(2, CommissionTiers.Validate(Tiers((0, 5), (10_000, 5))).Count);

    [Theory]
    [InlineData(-1)]
    [InlineData(100.5)]
    [InlineData(2.555)]
    public void Rates_are_percentages_with_two_decimals(decimal rate) =>
        Assert.Equal("invalid_percentage", CodeOf(() => CommissionTiers.Validate(Tiers((0, rate)))));

    [Fact]
    public void A_zero_rate_tier_sets_a_threshold() =>
        Assert.Equal(0m, CommissionTiers.Validate(Tiers((0, 0), (5_000, 5)))[0].RatePercent);

    [Fact]
    public void Tier_starts_are_amounts_in_cents() =>
        Assert.Equal("invalid_amount", CodeOf(() => CommissionTiers.Validate(Tiers((0, 3), (1000.001m, 5)))));

    [Fact]
    public void Tiers_are_described_with_their_ranges() =>
        Assert.Equal(
            "3% from 0.00 to 20,000.00; 5.5% from 20,000.00",
            CommissionTiers.Describe(Tiers((0, 3), (20_000, 5.5m))));
}

public class TierCalculatorTests
{
    private static readonly CommissionTier[] Bands = Tiers((0, 3), (20_000, 5), (50_000, 8));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(10_000, 300)]
    [InlineData(20_000, 600)]
    [InlineData(36_000, 1_400)]
    [InlineData(50_000, 2_100)]
    [InlineData(62_000, 3_060)]
    [InlineData(100_000, 6_100)]
    public void Marginal_tiers_pay_each_part_at_the_rate_of_its_tier(decimal sales, decimal commission) =>
        Assert.Equal(commission, TierCalculator.Calculate(sales, TierMethod.Marginal, Bands).Commission);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(29_999.99, 1_200.00)]
    [InlineData(30_000, 1_800)]
    [InlineData(57_000, 3_420)]
    [InlineData(60_000, 5_400)]
    [InlineData(62_000, 5_580)]
    public void Retroactive_tiers_pay_all_sales_at_the_rate_reached(decimal sales, decimal commission)
    {
        var tiers = Tiers((0, 4), (30_000, 6), (60_000, 9));

        Assert.Equal(commission, TierCalculator.Calculate(sales, TierMethod.Retroactive, tiers).Commission);
    }

    [Fact]
    public void Marginal_lines_show_how_much_fell_in_each_tier()
    {
        var result = TierCalculator.Calculate(62_000m, TierMethod.Marginal, Bands);

        Assert.Equal(
            [new TierLine(0, 20_000, 3, 20_000, 600), new TierLine(20_000, 50_000, 5, 30_000, 1_500), new TierLine(50_000, null, 8, 12_000, 960)],
            result.Lines);
    }

    [Fact]
    public void Retroactive_lines_put_all_sales_in_the_tier_reached()
    {
        var result = TierCalculator.Calculate(45_000m, TierMethod.Retroactive, Bands);

        Assert.Equal([0m, 45_000m, 0m], result.Lines.Select(l => l.Amount));
        Assert.Equal((2_250m, 5m), (result.Commission, result.EffectiveRate));
    }

    [Fact]
    public void Each_tier_rounds_its_commission_to_cents()
    {
        var result = TierCalculator.Calculate(333.33m, TierMethod.Marginal, Tiers((0, 3.33m)));

        Assert.Equal(11.10m, result.Commission);
    }

    [Theory]
    [InlineData(36_000, 3.89)]
    [InlineData(20_000, 3)]
    [InlineData(0, 0)]
    public void The_effective_rate_is_commission_over_sales(decimal sales, decimal rate) =>
        Assert.Equal(rate, TierCalculator.Calculate(sales, TierMethod.Marginal, Bands).EffectiveRate);

    [Fact]
    public void A_zero_threshold_tier_pays_nothing_below_it()
    {
        var result = TierCalculator.Calculate(12_000m, TierMethod.Marginal, Tiers((0, 0), (5_000, 5)));

        Assert.Equal(350m, result.Commission);
        Assert.Equal(2.92m, result.EffectiveRate);
    }

    [Fact]
    public void Negative_sales_are_a_programming_error() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => TierCalculator.Calculate(-1m, TierMethod.Marginal, Bands));
}

public class CommissionPlanTests
{
    [Fact]
    public void A_new_plan_is_a_draft_with_a_normalised_code()
    {
        var plan = new CommissionPlan(" std-2026 ", " Standard ", TierMethod.Marginal, Tiers((0, 3)), Now);

        Assert.Equal(("STD-2026", "Standard", PlanStatus.Draft), (plan.Code, plan.Name, plan.Status));
        Assert.Equal([PlanStatus.Active], plan.AllowedTransitions);
        Assert.Equal("Marginal: 3% from 0.00", plan.Describe());
    }

    [Fact]
    public void A_draft_can_change_its_method_and_tiers()
    {
        var plan = Draft(1, "STD", TierMethod.Marginal, (0, 3));

        plan.Update("Renamed", TierMethod.Retroactive, Tiers((0, 2), (10_000, 4)));

        Assert.Equal(("Renamed", TierMethod.Retroactive, 2), (plan.Name, plan.Method, plan.Tiers.Count));
    }

    [Fact]
    public void An_active_plan_cannot_change() =>
        Assert.Equal("plan_not_draft", CodeOf(() => Standard().Update("Renamed", TierMethod.Marginal, Tiers((0, 3)))));

    [Fact]
    public void A_plan_moves_from_draft_to_active_to_retired()
    {
        var plan = Draft(1, "STD", TierMethod.Marginal, (0, 3));

        plan.Activate(Now);
        plan.Retire(Now.AddDays(30));

        Assert.Equal((PlanStatus.Retired, Now, Now.AddDays(30)), (plan.Status, plan.ActivatedAt, plan.RetiredAt));
        Assert.Empty(plan.AllowedTransitions);
    }

    [Fact]
    public void A_draft_cannot_be_retired_and_a_retired_plan_cannot_return()
    {
        Assert.IsType<InvalidStatusTransitionException>(Assert.ThrowsAny<DomainException>(() => Draft(1, "X", TierMethod.Marginal, (0, 3)).Retire(Now)));
        var retired = Standard();
        retired.Retire(Now);

        var exception = Assert.Throws<InvalidStatusTransitionException>(() => retired.Activate(Now));

        Assert.Equal("Commission plan cannot move from Retired to Active.", exception.Message);
    }

    [Fact]
    public void Only_an_active_plan_can_be_assigned()
    {
        Standard().EnsureAssignable();
        Assert.Equal("plan_not_active", CodeOf(() => Draft(1, "X", TierMethod.Marginal, (0, 3)).EnsureAssignable()));
    }

    [Fact]
    public void An_unknown_method_is_refused() =>
        Assert.Equal("invalid_method", CodeOf(() => _ = new CommissionPlan("X", "X", (TierMethod)7, Tiers((0, 3)), Now)));

    [Fact]
    public void Codes_allow_letters_digits_and_dashes_only() =>
        Assert.Equal("invalid_code", CodeOf(() => _ = new CommissionPlan("STD 1", "X", TierMethod.Marginal, Tiers((0, 3)), Now)));
}
