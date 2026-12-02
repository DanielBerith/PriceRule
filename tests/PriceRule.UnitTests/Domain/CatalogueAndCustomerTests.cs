using PriceRule.Domain.Catalogue;
using PriceRule.Domain.Common;
using PriceRule.Domain.Customers;
using static PriceRule.UnitTests.TestData;

namespace PriceRule.UnitTests.Domain;

public class CatalogueAndCustomerTests
{
    [Fact]
    public void A_sku_is_trimmed_and_upper_cased()
    {
        var product = new Product("  tl-hammer ", new ProductDetails("Hammer", Tools, 24m), Now);

        Assert.Equal("TL-HAMMER", product.Sku);
        Assert.True(product.IsActive);
    }

    [Fact]
    public void A_sku_only_has_letters_digits_and_dashes() =>
        Assert.Equal("invalid_code", CodeOf(() => _ = new Product("TL HAMMER", new ProductDetails("Hammer", Tools, 24m), Now)));

    [Fact]
    public void The_base_price_is_checked_on_update()
    {
        var product = Product(1);

        Assert.Equal("invalid_price", CodeOf(() => product.Update(new ProductDetails("Hammer", Tools, 0m))));
        Assert.Equal(10m, product.BasePrice);
    }

    [Fact]
    public void An_inactive_product_cannot_be_priced()
    {
        var product = Product(1);
        product.Deactivate();

        var exception = Assert.Throws<BusinessRuleException>(product.EnsureActive);

        Assert.Equal("product_inactive", exception.Code);
        Assert.Equal("Product P-1 is inactive and cannot be priced.", exception.Message);
    }

    [Fact]
    public void Activating_and_deactivating_twice_is_rejected()
    {
        var product = Product(1);

        Assert.Equal("product_already_active", CodeOf(product.Activate));
        product.Deactivate();
        Assert.Equal("product_already_inactive", CodeOf(product.Deactivate));
    }

    [Fact]
    public void A_customer_can_move_between_groups_and_leave_them()
    {
        var customer = Customer(1, Trade);

        customer.Update("Customer 001", Wholesale);
        Assert.Equal(Wholesale, customer.CustomerGroupId);

        customer.Update("Customer 001", null);
        Assert.Null(customer.CustomerGroupId);
    }

    [Fact]
    public void An_inactive_customer_cannot_be_quoted()
    {
        var customer = Customer(1);
        customer.Deactivate();

        Assert.Equal("customer_inactive", CodeOf(customer.EnsureActive));
        Assert.Equal("customer_already_inactive", CodeOf(customer.Deactivate));
        customer.Activate();
        Assert.Equal("customer_already_active", CodeOf(customer.Activate));
    }

    [Fact]
    public void Groups_and_categories_are_renamed_but_keep_their_code()
    {
        var group = Group(1, "trade");
        var category = new Category("tools", "Tools", Now);

        group.Rename("Trade customers");
        category.Rename("Hand tools");

        Assert.Equal(("TRADE", "Trade customers"), (group.Code, group.Name));
        Assert.Equal(("TOOLS", "Hand tools"), (category.Code, category.Name));
    }

    [Fact]
    public void Records_are_the_same_when_one_object_or_when_saved_with_one_id()
    {
        var unsaved1 = new CustomerGroup("A", "A", Now);
        var unsaved2 = new CustomerGroup("A", "A", Now);

        Assert.True(unsaved1.IsSameAs(unsaved1));
        Assert.False(unsaved1.IsSameAs(unsaved2));
        Assert.True(Group(5, "A").IsSameAs(Group(5, "B")));
        Assert.False(Group(5, "A").IsSameAs(Group(6, "A")));
    }
}
