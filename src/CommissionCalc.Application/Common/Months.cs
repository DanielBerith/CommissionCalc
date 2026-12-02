using CommissionCalc.Domain.Common;

namespace CommissionCalc.Application.Common;

/// <summary>Validation for months written as yyyy-MM and for amounts and percentages in requests.</summary>
public static class Months
{
    public const string FormatMessage = "Must be a month in the form yyyy-MM.";

    public static ValidationBuilder Month(this ValidationBuilder builder, string? value, string field, bool required = false)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return required ? builder.AddError(field, "Required.") : builder;
        }

        return SalesPeriod.TryParse(value, out _) ? builder : builder.AddError(field, FormatMessage);
    }

    /// <summary>Reads a month from a route or query value, reporting a field error when it is not one.</summary>
    public static SalesPeriod Parse(string? value, string field) =>
        SalesPeriod.TryParse(value, out var period)
            ? period
            : throw new RequestValidationException(new Dictionary<string, string[]> { [field] = [FormatMessage] });

    public static SalesPeriod? ParseOptional(string? value) =>
        SalesPeriod.TryParse(value, out var period) ? period : null;

    public static ValidationBuilder Amount(this ValidationBuilder builder, decimal? value, string field, bool required = true) =>
        (required ? builder.Required(value, field) : builder).Decimal(value, field, 0, Money.MaxAmount, Money.Decimals);

    public static ValidationBuilder Percentage(this ValidationBuilder builder, decimal? value, string field, bool allowZero) =>
        builder.Required(value, field).Decimal(value, field, 0, 100, Money.Decimals, allowMinimum: allowZero);
}
