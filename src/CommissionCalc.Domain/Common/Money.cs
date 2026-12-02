using System.Globalization;

namespace CommissionCalc.Domain.Common;

/// <summary>Amounts in the one currency the engine works in, kept to cents.</summary>
public static class Money
{
    public const decimal MaxAmount = 100_000_000m;
    public const int Decimals = 2;

    public static decimal Round(decimal amount) => Math.Round(amount, Decimals, MidpointRounding.AwayFromZero);

    /// <summary>Checks an amount: more than zero, at most <see cref="MaxAmount"/>, in whole cents.</summary>
    public static decimal Amount(decimal value, string field)
    {
        if (value <= 0 || value > MaxAmount)
        {
            throw new BusinessRuleException("invalid_amount", $"{field} must be more than 0 and at most {Format(MaxAmount)}.");
        }

        if (Round(value) != value)
        {
            throw new BusinessRuleException("invalid_amount", $"{field} can have at most {Decimals} decimals.");
        }

        return value;
    }

    /// <summary>Checks a percentage from 0 to 100 with at most two decimals.</summary>
    public static decimal Percentage(decimal value, string field, bool allowZero)
    {
        if ((allowZero ? value < 0 : value <= 0) || value > 100 || Round(value) != value)
        {
            var lowest = allowZero ? "at least 0" : "more than 0";
            throw new BusinessRuleException("invalid_percentage", $"{field} must be {lowest} and at most 100, with at most 2 decimals.");
        }

        return value;
    }

    public static string Format(decimal amount) => amount.ToString("#,##0.00", CultureInfo.InvariantCulture);

    public static string Percent(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture) + "%";
}
