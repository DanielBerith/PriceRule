using PriceRule.Domain.Common;

namespace PriceRule.Domain.Customers;

/// <summary>
/// A price agreed with one customer for one product for a period. It takes precedence over every price list and
/// is a net price: volume breaks and promotions do not apply to it.
/// </summary>
public sealed class CustomerPrice : AggregateRoot
{
    public const string EntityName = "Customer price";

    private CustomerPrice()
    {
    }

    public CustomerPrice(int customerId, int productId, decimal unitPrice, ValidityPeriod period, IEnumerable<CustomerPrice> existing, DateTimeOffset now)
    {
        CustomerId = customerId;
        ProductId = productId;
        CreatedAt = now;
        Change(unitPrice, period, existing);
    }

    public int CustomerId { get; private set; }

    public int ProductId { get; private set; }

    public decimal UnitPrice { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    public DateOnly? ValidTo { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public ValidityPeriod Period => new(ValidFrom, ValidTo);

    public bool IsValidOn(DateOnly date) => Period.Contains(date);

    /// <summary>Changes the price or its period; it must not overlap another price for the same customer and product.</summary>
    public void Change(decimal unitPrice, ValidityPeriod period, IEnumerable<CustomerPrice> existing)
    {
        var clash = existing
            .Where(p => !p.IsSameAs(this) && p.CustomerId == CustomerId && p.ProductId == ProductId && p.Period.Overlaps(period))
            .OrderBy(p => p.ValidFrom)
            .FirstOrDefault();
        if (clash is not null)
        {
            throw new BusinessRuleException(
                "customer_price_overlap",
                $"Customer price {clash.Id} for the same customer and product already applies {clash.Period}.");
        }

        UnitPrice = Money.Price(unitPrice, "The unit price");
        ValidFrom = period.From;
        ValidTo = period.To;
    }
}
