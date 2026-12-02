using System.Reflection;
using PriceRule.Domain.Catalogue;
using PriceRule.Domain.Common;
using PriceRule.Domain.Customers;
using PriceRule.Domain.PriceLists;
using PriceRule.Domain.Pricing;
using PriceRule.Domain.Promotions;

namespace PriceRule.UnitTests;

/// <summary>Builders for the domain tests. The clock stands at Monday 16 March 2026, 09:00 UTC.</summary>
internal static class TestData
{
    public const int Tools = 1;
    public const int Safety = 2;
    public const int Trade = 10;
    public const int Wholesale = 11;

    public static readonly DateOnly Today = new(2026, 3, 16);
    public static readonly DateTimeOffset Now = new(2026, 3, 16, 9, 0, 0, TimeSpan.Zero);

    public static DateOnly Day(int offset) => Today.AddDays(offset);

    public static ValidityPeriod Period(int from, int? to = null) => new(Day(from), to is { } end ? Day(end) : null);

    public static Product Product(int id, decimal basePrice = 10m, int categoryId = Tools, string? sku = null) =>
        WithId(new Product(sku ?? $"P-{id}", new ProductDetails($"Product {id}", categoryId, basePrice), Now), id);

    public static Customer Customer(int id, int? groupId = null) =>
        WithId(new Customer($"C-{id:000}", $"Customer {id:000}", groupId, Now), id);

    public static CustomerGroup Group(int id, string code) => WithId(new CustomerGroup(code, $"Group {code}", Now), id);

    public static CustomerPrice CustomerPrice(int id, Customer customer, Product product, decimal price, int from = -30, int? to = null) =>
        WithId(new CustomerPrice(customer.Id, product.Id, price, Period(from, to), [], Now), id);

    /// <summary>A draft price list with the given prices.</summary>
    public static PriceList Draft(int id, string code, int? groupId = null, int from = -30, int? to = null, params (Product Product, decimal Price, VolumeBreak[] Breaks)[] prices)
    {
        var list = WithId(new PriceList(code, $"List {code}", groupId, Period(from, to), Now), id);
        foreach (var (product, price, breaks) in prices)
        {
            list.SetEntry(product.Id, price, breaks);
        }

        return list;
    }

    /// <summary>An active price list with the given prices, its events already dispatched.</summary>
    public static PriceList Active(int id, string code, int? groupId = null, int from = -30, int? to = null, params (Product Product, decimal Price, VolumeBreak[] Breaks)[] prices)
    {
        var list = Draft(id, code, groupId, from, to, prices);
        list.Activate([], Today, "user1", Now);
        list.ClearDomainEvents();
        return list;
    }

    public static (Product, decimal, VolumeBreak[]) Price(Product product, decimal price, params VolumeBreak[] breaks) => (product, price, breaks);

    public static VolumeBreak From(int quantity, decimal price) => new(quantity, price);

    public static PromotionTerms Terms(
        DiscountType type = DiscountType.Percentage,
        decimal value = 10m,
        int starts = -1,
        int ends = 10,
        bool exclusive = false,
        PromotionTarget target = PromotionTarget.AllProducts,
        int? categoryId = null,
        IReadOnlyList<int>? productIds = null,
        int? groupId = null,
        int minQuantity = 1) =>
        new("Promotion", type, value, Day(starts), Day(ends), exclusive, target, categoryId, productIds, groupId, minQuantity);

    public static Promotion Draft(int id, string code, PromotionTerms terms) => WithId(new Promotion(code, terms, Now), id);

    /// <summary>A published promotion: running when it has started, otherwise scheduled; its events already dispatched.</summary>
    public static Promotion Published(int id, string code, PromotionTerms terms)
    {
        var promotion = Draft(id, code, terms);
        promotion.Activate(terms.StartsOn > Today ? Today : terms.StartsOn, "user1", Now);
        promotion.ClearDomainEvents();
        return promotion;
    }

    public static PricingContext Context(
        Customer? customer = null,
        CustomerGroup? group = null,
        IReadOnlyList<CustomerPrice>? customerPrices = null,
        PriceList? groupList = null,
        PriceList? generalList = null,
        IReadOnlyList<Promotion>? promotions = null,
        DateOnly? date = null) =>
        new(
            date ?? Today,
            customer,
            group,
            customerPrices ?? [],
            groupList,
            generalList,
            promotions ?? [],
            new Dictionary<int, string> { [Trade] = "TRADE", [Wholesale] = "WHOLESALE" },
            new Dictionary<int, string> { [Tools] = "TOOLS", [Safety] = "SAFETY" });

    public static string CodeOf(Action action) => Assert.Throws<BusinessRuleException>(action).Code;

    /// <summary>Gives an entity the id the database would, for tests that refer to it.</summary>
    public static T WithId<T>(T entity, int id)
        where T : Entity
    {
        typeof(Entity).GetProperty(nameof(Entity.Id), BindingFlags.Public | BindingFlags.Instance)!.SetValue(entity, id);
        return entity;
    }
}
