using PriceRule.Application.Catalogue;
using PriceRule.Application.Common;
using PriceRule.Application.Customers;
using PriceRule.Application.PriceLists;
using PriceRule.Application.Promotions;
using PriceRule.Application.Quotes;
using PriceRule.Domain.PriceLists;
using PriceRule.Domain.Promotions;
using static PriceRule.UnitTests.TestData;

namespace PriceRule.UnitTests.Application;

public class RequestValidatorTests
{
    private static string[] Errors(ValidationResult result, string field) =>
        result.Errors.TryGetValue(field, out var errors) ? errors : [];

    private static CreatePromotionRequest Promotion(
        DiscountType? type = DiscountType.Percentage,
        decimal? value = 10m,
        PromotionTarget? target = PromotionTarget.AllProducts,
        int? categoryId = null,
        IReadOnlyList<int>? productIds = null,
        int starts = 0,
        int ends = 10,
        int? minQuantity = null) =>
        new("SPRING", "Spring sale", type, value, Day(starts), Day(ends), target, CategoryId: categoryId, ProductIds: productIds, MinQuantity: minQuantity);

    [Fact]
    public void A_valid_product_passes() =>
        Assert.True(ProductService.Validate(new CreateProductRequest("TL-1", "Hammer", 1, 24m)).IsValid);

    [Fact]
    public void A_product_needs_a_sku_name_category_and_base_price()
    {
        var result = ProductService.Validate(new CreateProductRequest(null, " ", null, null));

        Assert.Equal(["sku", "name", "categoryId", "basePrice"], result.Errors.Keys);
    }

    [Theory]
    [InlineData("0", "Must be greater than 0.")]
    [InlineData("1000000.01", "Must be at most 1000000.")]
    [InlineData("1.234", "Can have at most 2 decimals.")]
    public void A_base_price_is_a_price(string price, string message) =>
        Assert.Equal([message], Errors(ProductService.Validate(new UpdateProductRequest("Hammer", 1, decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture))), "basePrice"));

    [Fact]
    public void A_sku_has_only_letters_digits_and_dashes() =>
        Assert.Equal([Codes.PatternMessage], Errors(ProductService.Validate(new CreateProductRequest("TL 1", "Hammer", 1, 24m)), "sku"));

    [Fact]
    public void A_customer_group_is_optional_but_must_be_an_id()
    {
        Assert.True(CustomerService.Validate(new CreateCustomerRequest("C-1", "Customer 001", null)).IsValid);
        Assert.Equal(["Must be a positive number."], Errors(CustomerService.Validate(new CreateCustomerRequest("C-1", "Customer 001", 0)), "customerGroupId"));
    }

    [Fact]
    public void Customers_without_a_group_cannot_be_asked_for_in_a_group() =>
        Assert.Equal(
            ["Cannot be false together with customerGroupId."],
            Errors(CustomerService.Validate(new CustomerQuery(CustomerGroupId: 1, HasGroup: false)), "hasGroup"));

    [Fact]
    public void A_customer_price_needs_its_terms()
    {
        var result = CustomerPriceService.Validate(new CreateCustomerPriceRequest(null, null, null, null, null));

        Assert.Equal(["customerId", "productId", "unitPrice", "validFrom"], result.Errors.Keys);
    }

    [Fact]
    public void A_customer_price_cannot_end_before_it_starts() =>
        Assert.Equal(
            ["Must be on or after validFrom."],
            Errors(CustomerPriceService.Validate(new UpdateCustomerPriceRequest(10m, Day(5), Day(4))), "validTo"));

    [Fact]
    public void Dates_are_kept_within_sensible_bounds() =>
        Assert.Equal(
            ["Must be between 2000-01-01 and 2100-12-31."],
            Errors(CustomerPriceService.Validate(new CustomerPriceQuery(ValidOn: new DateOnly(1999, 12, 31))), "validOn"));

    [Fact]
    public void A_price_list_needs_a_code_name_and_start()
    {
        var result = PriceListService.Validate(new CreatePriceListRequest(null, null, null, null, null));

        Assert.Equal(["code", "name", "validFrom"], result.Errors.Keys);
    }

    [Fact]
    public void Volume_breaks_are_checked_one_by_one()
    {
        var result = PriceListService.Validate(new SetEntryRequest(10m, [new VolumeBreakRequest(1, 9m), new VolumeBreakRequest(null, 0m), null!]));

        Assert.Equal(["Must be between 2 and 100000."], Errors(result, "breaks[0].minQuantity"));
        Assert.Equal(["Required."], Errors(result, "breaks[1].minQuantity"));
        Assert.Equal(["Must be greater than 0."], Errors(result, "breaks[1].unitPrice"));
        Assert.Equal(["Required."], Errors(result, "breaks[2]"));
    }

    [Fact]
    public void A_price_has_at_most_ten_breaks()
    {
        var breaks = Enumerable.Range(2, 11).Select(q => new VolumeBreakRequest(q, 5m)).ToList();

        Assert.Equal(["Can have at most 10 items."], Errors(PriceListService.Validate(new SetEntryRequest(10m, breaks)), "breaks"));
    }

    [Fact]
    public void Ending_a_list_needs_the_new_end_date() =>
        Assert.Equal(["Required."], Errors(PriceListService.Validate(new EndPriceListRequest(null)), "validTo"));

    [Fact]
    public void A_copy_needs_its_own_code_name_and_start() =>
        Assert.Equal(["code", "name", "validFrom"], PriceListService.Validate(new CopyPriceListRequest(null, null, null, null)).Errors.Keys);

    [Fact]
    public void General_lists_cannot_be_asked_for_in_a_group()
    {
        var result = PriceListService.Validate(new PriceListQuery(CustomerGroupId: 1, IsGeneral: true, Status: (PriceListStatus)9));

        Assert.Equal(["Cannot be true together with customerGroupId."], Errors(result, "isGeneral"));
        Assert.Equal(["Must be one of: Draft, Active, Archived."], Errors(result, "status"));
    }

    [Fact]
    public void A_valid_promotion_passes() => Assert.True(PromotionService.Validate(Promotion()).IsValid);

    [Fact]
    public void A_promotion_needs_its_terms()
    {
        var result = PromotionService.Validate(new CreatePromotionRequest(null, null, null, null, null, null, null));

        Assert.Equal(["code", "name", "discountType", "value", "startsOn", "endsOn", "target"], result.Errors.Keys);
    }

    [Fact]
    public void A_percentage_is_at_most_100() =>
        Assert.Equal(["Must be at most 100."], Errors(PromotionService.Validate(Promotion(value: 100.5m)), "value"));

    [Fact]
    public void A_fixed_amount_can_be_more_than_100() =>
        Assert.True(PromotionService.Validate(Promotion(DiscountType.FixedAmount, 150m)).IsValid);

    [Fact]
    public void A_promotion_runs_for_at_most_366_days() =>
        Assert.Equal(["A promotion can run for at most 366 days."], Errors(PromotionService.Validate(Promotion(ends: 366)), "endsOn"));

    [Fact]
    public void A_category_promotion_names_the_category_only()
    {
        var result = PromotionService.Validate(Promotion(target: PromotionTarget.Category, productIds: [1]));

        Assert.Equal(["Required when the target is Category."], Errors(result, "categoryId"));
        Assert.Equal(["Must be empty when the target is Category."], Errors(result, "productIds"));
    }

    [Fact]
    public void A_product_promotion_names_products_only()
    {
        var result = PromotionService.Validate(Promotion(target: PromotionTarget.Products, categoryId: 1));

        Assert.Equal(["Required when the target is Products."], Errors(result, "productIds"));
        Assert.Equal(["Must be empty when the target is Products."], Errors(result, "categoryId"));
    }

    [Fact]
    public void A_promotion_on_all_products_names_neither()
    {
        var result = PromotionService.Validate(Promotion(categoryId: 1, productIds: [1]));

        Assert.Equal(["Must be empty when the target is AllProducts."], Errors(result, "categoryId"));
        Assert.Equal(["Must be empty when the target is AllProducts."], Errors(result, "productIds"));
    }

    [Fact]
    public void Products_are_named_once_and_by_positive_id() =>
        Assert.Equal(
            ["Must contain positive numbers.", "Must not repeat an item."],
            Errors(PromotionService.Validate(Promotion(target: PromotionTarget.Products, productIds: [0, 3, 3])), "productIds"));

    [Fact]
    public void The_minimum_quantity_is_between_1_and_10000() =>
        Assert.Equal(["Must be between 1 and 10000."], Errors(PromotionService.Validate(Promotion(minQuantity: 0)), "minQuantity"));

    [Fact]
    public void A_cancellation_reason_has_a_maximum_length() =>
        Assert.Equal(["Must be at most 500 characters."], Errors(PromotionService.Validate(new CancelPromotionRequest(new string('x', 501))), "reason"));

    [Fact]
    public void A_quote_needs_lines() =>
        Assert.Equal(["Required."], Errors(QuoteService.Validate(new QuoteRequest(null, null, [])), "lines"));

    [Fact]
    public void A_quote_line_names_its_product_one_way_and_a_quantity()
    {
        var result = QuoteService.Validate(new QuoteRequest(null, null,
        [
            new QuoteLineRequest(1, "TL-1", 1),
            new QuoteLineRequest(null, null, 1),
            new QuoteLineRequest(1, null, null),
            new QuoteLineRequest(null, "TL-1", 100_001),
            null!,
        ]));

        Assert.Equal(["Give either productId or sku."], Errors(result, "lines[0]"));
        Assert.Equal(["Give either productId or sku."], Errors(result, "lines[1]"));
        Assert.Equal(["Required."], Errors(result, "lines[2].quantity"));
        Assert.Equal(["Must be between 1 and 100000."], Errors(result, "lines[3].quantity"));
        Assert.Equal(["Required."], Errors(result, "lines[4]"));
    }

    [Fact]
    public void A_quote_has_at_most_100_lines()
    {
        var lines = Enumerable.Range(1, 101).Select(i => new QuoteLineRequest(i, null, 1)).ToList();

        Assert.Equal(["Can have at most 100 items."], Errors(QuoteService.Validate(new QuoteRequest(null, null, lines)), "lines"));
    }

    [Fact]
    public void A_product_price_query_checks_quantity_and_customer()
    {
        var result = QuoteService.Validate(new ProductPriceQuery(CustomerId: -1, Quantity: 0));

        Assert.Equal(["customerId", "quantity"], result.Errors.Keys);
    }
}
