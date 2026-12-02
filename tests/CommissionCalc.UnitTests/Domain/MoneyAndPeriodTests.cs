using CommissionCalc.Domain.Common;
using static CommissionCalc.UnitTests.TestData;

namespace CommissionCalc.UnitTests.Domain;

public class MoneyTests
{
    [Theory]
    [InlineData(1.005, 1.01)]
    [InlineData(1.004, 1.00)]
    [InlineData(-1.005, -1.01)]
    [InlineData(116.695, 116.70)]
    public void Amounts_round_to_cents_away_from_zero(decimal value, decimal expected) =>
        Assert.Equal(expected, Money.Round(value));

    [Theory]
    [InlineData(0.01)]
    [InlineData(5_000)]
    [InlineData(100_000_000)]
    public void Positive_amounts_in_cents_are_accepted(decimal value) =>
        Assert.Equal(value, Money.Amount(value, "The amount"));

    [Theory]
    [InlineData(0, "The amount must be more than 0 and at most 100,000,000.00.")]
    [InlineData(-5, "The amount must be more than 0 and at most 100,000,000.00.")]
    [InlineData(100_000_000.01, "The amount must be more than 0 and at most 100,000,000.00.")]
    [InlineData(10.001, "The amount can have at most 2 decimals.")]
    public void Other_amounts_are_refused(decimal value, string message)
    {
        var exception = Assert.Throws<BusinessRuleException>(() => Money.Amount(value, "The amount"));

        Assert.Equal(("invalid_amount", message), (exception.Code, exception.Message));
    }

    [Theory]
    [InlineData(0, true, true)]
    [InlineData(0, false, false)]
    [InlineData(0.01, false, true)]
    [InlineData(100, false, true)]
    [InlineData(100.01, true, false)]
    [InlineData(-1, true, false)]
    [InlineData(12.345, true, false)]
    public void Percentages_run_from_0_to_100_with_two_decimals(decimal value, bool allowZero, bool valid)
    {
        if (valid)
        {
            Assert.Equal(value, Money.Percentage(value, "Rate", allowZero));
        }
        else
        {
            Assert.Equal("invalid_percentage", CodeOf(() => Money.Percentage(value, "Rate", allowZero)));
        }
    }

    [Fact]
    public void Amounts_and_percentages_are_formatted_invariantly()
    {
        Assert.Equal("1,234,567.50", Money.Format(1_234_567.5m));
        Assert.Equal("0.00", Money.Format(0m));
        Assert.Equal("5.5%", Money.Percent(5.50m));
        Assert.Equal("3%", Money.Percent(3.00m));
        Assert.Equal("3.89%", Money.Percent(3.89m));
    }
}

public class SalesPeriodTests
{
    [Fact]
    public void A_period_runs_from_the_first_to_the_last_day_of_its_month()
    {
        Assert.Equal((new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)), (February.Start, February.End));
        Assert.Equal(new DateOnly(2028, 2, 29), new SalesPeriod(2028, 2).End);
        Assert.Equal(new DateOnly(2026, 12, 31), new SalesPeriod(2026, 12).End);
    }

    [Fact]
    public void Next_and_previous_cross_year_ends()
    {
        Assert.Equal(new SalesPeriod(2027, 1), new SalesPeriod(2026, 12).Next);
        Assert.Equal(new SalesPeriod(2025, 12), January.Previous);
    }

    [Theory]
    [InlineData(1999, 12)]
    [InlineData(2101, 1)]
    [InlineData(2026, 0)]
    [InlineData(2026, 13)]
    public void Months_outside_the_supported_range_are_refused(int year, int month) =>
        Assert.Equal("invalid_period", CodeOf(() => _ = new SalesPeriod(year, month)));

    [Theory]
    [InlineData("2026-03", 2026, 3)]
    [InlineData(" 2026-11 ", 2026, 11)]
    [InlineData("2000-01", 2000, 1)]
    [InlineData("2100-12", 2100, 12)]
    public void Months_are_read_as_yyyy_MM(string text, int year, int month)
    {
        Assert.True(SalesPeriod.TryParse(text, out var period));
        Assert.Equal(new SalesPeriod(year, month), period);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2026-3")]
    [InlineData("2026-13")]
    [InlineData("2026/03")]
    [InlineData("2026-03-01")]
    [InlineData("1999-12")]
    [InlineData("2101-01")]
    [InlineData("March")]
    public void Other_text_is_not_a_month(string? text)
    {
        Assert.False(SalesPeriod.TryParse(text, out _));
        if (text is not null)
        {
            Assert.Equal("invalid_period", CodeOf(() => SalesPeriod.Parse(text)));
        }
    }

    [Fact]
    public void Periods_compare_in_calendar_order()
    {
        Assert.True(new SalesPeriod(2025, 12) < January);
        Assert.True(March > February);
        Assert.True(March >= new SalesPeriod(2026, 3) && March <= new SalesPeriod(2026, 3));
        Assert.Equal(new[] { January, February, March }, new[] { March, January, February }.Order());
    }

    [Fact]
    public void A_period_contains_the_dates_of_its_month_only()
    {
        Assert.True(March.Contains(new DateOnly(2026, 3, 1)));
        Assert.True(March.Contains(new DateOnly(2026, 3, 31)));
        Assert.False(March.Contains(new DateOnly(2026, 4, 1)));
        Assert.False(March.Contains(new DateOnly(2025, 3, 15)));
        Assert.Equal(March, SalesPeriod.Of(Today));
    }

    [Fact]
    public void A_period_is_written_as_yyyy_MM() => Assert.Equal("2026-03", March.ToString());
}
