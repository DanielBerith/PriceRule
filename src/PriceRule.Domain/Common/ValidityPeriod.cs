using System.Globalization;

namespace PriceRule.Domain.Common;

/// <summary>The days something applies, from <see cref="From"/> up to and including <see cref="To"/>; open-ended without an end.</summary>
public readonly record struct ValidityPeriod
{
    public ValidityPeriod(DateOnly from, DateOnly? to)
    {
        if (to is { } end && end < from)
        {
            throw new BusinessRuleException("invalid_validity", "The end date cannot be before the start date.");
        }

        From = from;
        To = to;
    }

    public DateOnly From { get; }

    public DateOnly? To { get; }

    public bool Contains(DateOnly date) => date >= From && (To is not { } end || date <= end);

    public bool Overlaps(ValidityPeriod other) =>
        From <= (other.To ?? DateOnly.MaxValue) && other.From <= (To ?? DateOnly.MaxValue);

    /// <summary>Whether the last day has passed by <paramref name="date"/>.</summary>
    public bool HasEndedBefore(DateOnly date) => To is { } end && end < date;

    public override string ToString() => To is { } end
        ? string.Create(CultureInfo.InvariantCulture, $"from {From:yyyy-MM-dd} to {end:yyyy-MM-dd}")
        : string.Create(CultureInfo.InvariantCulture, $"from {From:yyyy-MM-dd} with no end date");
}
