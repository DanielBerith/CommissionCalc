using System.Globalization;

namespace CommissionCalc.Domain.Common;

/// <summary>A calendar month that commission is calculated for, written as yyyy-MM.</summary>
public readonly record struct SalesPeriod : IComparable<SalesPeriod>
{
    public const int FirstYear = 2000;
    public const int LastYear = 2100;

    public SalesPeriod(int year, int month)
    {
        if (year < FirstYear || year > LastYear || month < 1 || month > 12)
        {
            throw new BusinessRuleException("invalid_period", $"A period is a month between {FirstYear}-01 and {LastYear}-12.");
        }

        Year = year;
        Month = month;
    }

    public int Year { get; }

    public int Month { get; }

    public DateOnly Start => new(Year, Month, 1);

    public DateOnly End => Start.AddMonths(1).AddDays(-1);

    public SalesPeriod Next => Of(Start.AddMonths(1));

    public SalesPeriod Previous => Of(Start.AddMonths(-1));

    public static SalesPeriod Of(DateOnly date) => new(date.Year, date.Month);

    public static bool TryParse(string? text, out SalesPeriod period)
    {
        period = default;
        if (text is null
            || !DateOnly.TryParseExact(text.Trim() + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
            || start.Year < FirstYear
            || start.Year > LastYear)
        {
            return false;
        }

        period = Of(start);
        return true;
    }

    public static SalesPeriod Parse(string text) =>
        TryParse(text, out var period)
            ? period
            : throw new BusinessRuleException("invalid_period", $"'{text}' is not a month in the form yyyy-MM.");

    public bool Contains(DateOnly date) => date.Year == Year && date.Month == Month;

    public int CompareTo(SalesPeriod other) => (Year * 12 + Month).CompareTo(other.Year * 12 + other.Month);

    public static bool operator <(SalesPeriod left, SalesPeriod right) => left.CompareTo(right) < 0;

    public static bool operator >(SalesPeriod left, SalesPeriod right) => left.CompareTo(right) > 0;

    public static bool operator <=(SalesPeriod left, SalesPeriod right) => left.CompareTo(right) <= 0;

    public static bool operator >=(SalesPeriod left, SalesPeriod right) => left.CompareTo(right) >= 0;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Year:0000}-{Month:00}");
}
