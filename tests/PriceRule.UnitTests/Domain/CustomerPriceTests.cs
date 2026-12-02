using PriceRule.Domain.Common;
using PriceRule.Domain.Customers;
using static PriceRule.UnitTests.TestData;

namespace PriceRule.UnitTests.Domain;

public class CustomerPriceTests
{
    private static readonly PriceRule.Domain.Customers.Customer Buyer = Customer(1);
    private static readonly PriceRule.Domain.Catalogue.Product Drill = Product(2, 129m);

    [Fact]
    public void A_price_cannot_overlap_another_for_the_same_customer_and_product()
    {
        var existing = CustomerPrice(1, Buyer, Drill, 99m, -30, 30);

        var exception = Assert.Throws<BusinessRuleException>(() =>
            new CustomerPrice(Buyer.Id, Drill.Id, 95m, Period(30), [existing], Now));

        Assert.Equal("customer_price_overlap", exception.Code);
        Assert.Equal("Customer price 1 for the same customer and product already applies from 2026-02-14 to 2026-04-15.", exception.Message);
    }

    [Fact]
    public void A_price_may_start_the_day_after_the_previous_one_ends()
    {
        var existing = CustomerPrice(1, Buyer, Drill, 99m, -30, 30);

        var next = new CustomerPrice(Buyer.Id, Drill.Id, 95m, Period(31), [existing], Now);

        Assert.Equal(Day(31), next.ValidFrom);
        Assert.Null(next.ValidTo);
    }

    [Fact]
    public void Prices_for_other_customers_or_products_do_not_count()
    {
        var otherCustomer = CustomerPrice(1, Customer(9), Drill, 99m);
        var otherProduct = CustomerPrice(2, Buyer, Product(9), 99m);

        var price = new CustomerPrice(Buyer.Id, Drill.Id, 95m, Period(-30), [otherCustomer, otherProduct], Now);

        Assert.Equal(95m, price.UnitPrice);
    }

    [Fact]
    public void Changing_a_price_does_not_clash_with_itself()
    {
        var price = CustomerPrice(1, Buyer, Drill, 99m, -30, 30);
        var loadedCopy = CustomerPrice(1, Buyer, Drill, 99m, -30, 30);

        price.Change(97m, Period(-30, 60), [loadedCopy]);

        Assert.Equal((97m, Day(60)), (price.UnitPrice, price.ValidTo));
    }

    [Fact]
    public void Two_unsaved_prices_are_checked_against_each_other()
    {
        var first = new CustomerPrice(Buyer.Id, Drill.Id, 99m, Period(0, 10), [], Now);

        Assert.Equal("customer_price_overlap", CodeOf(() => _ = new CustomerPrice(Buyer.Id, Drill.Id, 98m, Period(5, 15), [first], Now)));
    }

    [Fact]
    public void A_price_applies_within_its_period_only()
    {
        var price = CustomerPrice(1, Buyer, Drill, 99m, -5, 5);

        Assert.True(price.IsValidOn(Today));
        Assert.True(price.IsValidOn(Day(5)));
        Assert.False(price.IsValidOn(Day(6)));
    }

    [Fact]
    public void The_unit_price_must_be_a_valid_price() =>
        Assert.Equal("invalid_price", CodeOf(() => _ = new CustomerPrice(Buyer.Id, Drill.Id, 0.001m, Period(0), [], Now)));
}
