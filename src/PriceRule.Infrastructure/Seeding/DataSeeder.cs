using PriceRule.Application.Common;
using PriceRule.Domain.Catalogue;
using PriceRule.Domain.Common;
using PriceRule.Domain.Customers;
using PriceRule.Domain.PriceLists;
using PriceRule.Domain.Promotions;
using PriceRule.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace PriceRule.Infrastructure.Seeding;

/// <summary>
/// Loads sample data into an empty database, dated relative to today so that every pricing case is present:
/// <list type="bullet">
/// <item>an archived general price list, the current one ending in 29 days and the next one from day 30;</item>
/// <item>group price lists for trade and wholesale customers, a draft group list, and a group without a list;</item>
/// <item>volume breaks; a product on no price list, priced at its base price; an inactive product;</item>
/// <item>customer prices that are current, expired and open-ended;</item>
/// <item>combinable and exclusive promotions, where each kind wins somewhere;</item>
/// <item>promotions limited to a customer group or a minimum quantity;</item>
/// <item>promotions that are scheduled, ended, cancelled or still a draft.</item>
/// </list>
/// </summary>
public sealed class DataSeeder(AppDbContext db, TimeProvider timeProvider)
{
    private readonly Dictionary<string, Category> _categories = [];
    private readonly Dictionary<string, Product> _products = [];
    private readonly Dictionary<string, CustomerGroup> _groups = [];
    private readonly Dictionary<string, Customer> _customers = [];
    private DateOnly _today;

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        if (await db.Categories.AnyAsync(cancellationToken))
        {
            return;
        }

        _today = timeProvider.Today();
        await SeedCatalogueAsync(cancellationToken);
        await SeedCustomersAsync(cancellationToken);
        await SeedPriceListsAsync(cancellationToken);
        await SeedCustomerPricesAsync(cancellationToken);
        await SeedPromotionsAsync(cancellationToken);
    }

    private async Task SeedCatalogueAsync(CancellationToken cancellationToken)
    {
        foreach (var (code, name) in new[]
        {
            ("TOOLS", "Hand tools"),
            ("FAST", "Fasteners"),
            ("SAFETY", "Safety equipment"),
            ("PAINT", "Paint and finishes"),
        })
        {
            _categories[code] = new Category(code, name, At(-180));
        }

        db.Categories.AddRange(_categories.Values);
        await db.SaveChangesAsync(cancellationToken);

        foreach (var (sku, name, category, basePrice) in new[]
        {
            ("TL-HAMMER", "Claw hammer", "TOOLS", 24.00m),
            ("TL-DRILL", "Cordless drill", "TOOLS", 129.00m),
            ("TL-SAW", "Hand saw", "TOOLS", 32.00m),
            ("TL-LEVEL", "Spirit level", "TOOLS", 21.00m),
            ("TL-PLANE", "Wood plane", "TOOLS", 35.00m),
            ("FS-SCREW-100", "Wood screws, box of 100", "FAST", 6.50m),
            ("FS-BOLT-50", "Hex bolts, box of 50", "FAST", 9.80m),
            ("SF-GLOVES", "Work gloves", "SAFETY", 7.20m),
            ("SF-HELMET", "Safety helmet", "SAFETY", 18.50m),
            ("PT-WHITE-5L", "White paint, 5 litres", "PAINT", 42.00m),
            ("PT-BRUSH", "Paint brush set", "PAINT", 12.00m),
        })
        {
            _products[sku] = new Product(sku, new ProductDetails(name, _categories[category].Id, basePrice), At(-180));
        }

        // Discontinued: it can no longer be quoted.
        _products["TL-PLANE"].Deactivate();
        db.Products.AddRange(_products.Values);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task SeedCustomersAsync(CancellationToken cancellationToken)
    {
        foreach (var (code, name) in new[]
        {
            ("TRADE", "Trade customers"),
            ("WHOLESALE", "Wholesale customers"),
            ("EDU", "Schools and colleges"),
        })
        {
            _groups[code] = new CustomerGroup(code, name, At(-180));
        }

        db.CustomerGroups.AddRange(_groups.Values);
        await db.SaveChangesAsync(cancellationToken);

        foreach (var (number, group) in new[]
        {
            ("C-001", "TRADE"),
            ("C-002", "WHOLESALE"),
            ("C-003", null),
            ("C-004", "TRADE"),
            ("C-005", "EDU"),
            ("C-006", null),
        })
        {
            _customers[number] = new Customer(number, $"Customer {number[2..]}", group is null ? null : _groups[group].Id, At(-180));
        }

        _customers["C-006"].Deactivate();
        db.Customers.AddRange(_customers.Values);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task SeedPriceListsAsync(CancellationToken cancellationToken)
    {
        var activeGeneral = new List<PriceList>();

        // Last quarter's general prices: used, then archived.
        var previous = List("GEN-PREVIOUS", "General prices, previous period", null, -120, -31);
        Prices(previous, ("TL-HAMMER", 21.00m), ("TL-DRILL", 115.00m), ("FS-SCREW-100", 5.60m), ("SF-GLOVES", 6.50m), ("PT-WHITE-5L", 38.00m));
        previous.Activate(activeGeneral, _today.AddDays(-121), "user1", At(-121));
        previous.Archive(At(-30));
        activeGeneral.Add(previous);

        // The current general prices, brought to an end the day before the next list starts.
        var current = List("GEN-CURRENT", "General prices", null, -30, null);
        Prices(
            current,
            ("TL-HAMMER", 22.00m, [new VolumeBreak(10, 20.00m), new VolumeBreak(50, 18.50m)]),
            ("TL-DRILL", 119.00m, [new VolumeBreak(5, 112.00m)]),
            ("TL-SAW", 30.00m, []),
            ("FS-SCREW-100", 5.90m, [new VolumeBreak(10, 5.40m), new VolumeBreak(100, 4.90m)]),
            ("FS-BOLT-50", 9.20m, [new VolumeBreak(20, 8.50m)]),
            ("SF-GLOVES", 6.80m, []),
            ("SF-HELMET", 17.50m, []),
            ("PT-WHITE-5L", 39.00m, [new VolumeBreak(4, 36.00m)]),
            ("PT-BRUSH", 11.00m, []));
        current.Activate(activeGeneral, _today.AddDays(-31), "user1", At(-31));
        current.EndOn(_today.AddDays(29), _today);
        activeGeneral.Add(current);

        // The next general prices, copied from the current list with some increases.
        var next = current.CopyAs("GEN-NEXT", "General prices, next period", new ValidityPeriod(_today.AddDays(30), null), At(-2));
        Prices(next, ("TL-HAMMER", 23.00m, [new VolumeBreak(10, 21.00m), new VolumeBreak(50, 19.50m)]), ("PT-WHITE-5L", 41.00m, [new VolumeBreak(4, 38.00m)]));
        next.Activate(activeGeneral, _today, "user1", At(-1));

        // Trade prices cover a few products; the rest fall back to the general list.
        var trade = List("TRADE-2026", "Trade prices", "TRADE", -30, null);
        Prices(
            trade,
            ("TL-HAMMER", 20.00m, []),
            ("TL-DRILL", 110.00m, [new VolumeBreak(5, 104.00m)]),
            ("FS-SCREW-100", 5.20m, [new VolumeBreak(50, 4.60m)]),
            ("SF-GLOVES", 6.00m, []));
        trade.Activate([], _today.AddDays(-31), "user2", At(-31));

        var wholesale = List("WHOLESALE-2026", "Wholesale prices", "WHOLESALE", -60, 120);
        Prices(
            wholesale,
            ("FS-SCREW-100", 4.80m, [new VolumeBreak(100, 4.20m), new VolumeBreak(500, 3.90m)]),
            ("FS-BOLT-50", 8.00m, [new VolumeBreak(100, 7.20m)]),
            ("SF-GLOVES", 5.50m, [new VolumeBreak(100, 4.90m)]),
            ("SF-HELMET", 15.00m, []));
        wholesale.Activate([], _today.AddDays(-61), "user2", At(-61));

        // Being prepared: a draft is never used for quotes.
        var draft = List("WHOLESALE-NEXT", "Wholesale prices, next period", "WHOLESALE", 121, null);
        Prices(draft, ("FS-SCREW-100", 5.00m, [new VolumeBreak(100, 4.40m)]));

        db.PriceLists.AddRange(previous, current, next, trade, wholesale, draft);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task SeedCustomerPricesAsync(CancellationToken cancellationToken)
    {
        var agreed = new List<CustomerPrice>();
        foreach (var (customer, sku, price, from, to) in new (string, string, decimal, int, int?)[]
        {
            ("C-004", "TL-DRILL", 99.00m, -30, 60),
            ("C-004", "PT-WHITE-5L", 35.00m, -120, -31),
            ("C-004", "PT-WHITE-5L", 34.00m, 30, null),
            ("C-002", "SF-HELMET", 14.00m, -10, null),
        })
        {
            agreed.Add(new CustomerPrice(
                _customers[customer].Id,
                _products[sku].Id,
                price,
                new ValidityPeriod(_today.AddDays(from), to is { } end ? _today.AddDays(end) : null),
                agreed,
                At(from - 1)));
        }

        db.CustomerPrices.AddRange(agreed);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task SeedPromotionsAsync(CancellationToken cancellationToken)
    {
        // Running and combinable: 10% off tools, 0.50 off gloves.
        var springTools = Promotion("SPRING-TOOLS", "Spring tools sale", DiscountType.Percentage, 10m, -7, 21, false, category: "TOOLS");
        var gloves = Promotion("GLOVES-050", "Gloves discount", DiscountType.FixedAmount, 0.50m, -7, 21, false, products: ["SF-GLOVES"]);

        // Exclusive: 15% off safety equipment beats the gloves discount; 5.00 off drills and saws beats 10% only
        // on the cheaper saw.
        var safety = Promotion("SAFETY-15", "Safety week", DiscountType.Percentage, 15m, -3, 10, true, category: "SAFETY");
        var sawDrill = Promotion("SAW-DRILL-5", "Saw and drill deal", DiscountType.FixedAmount, 5.00m, -5, 25, true, products: ["TL-DRILL", "TL-SAW"]);

        // Limited: trade customers only, from 2 tins; screws from 200 boxes.
        var tradePaint = Promotion("TRADE-PAINT", "Trade paint offer", DiscountType.FixedAmount, 5.00m, -14, 45, false, products: ["PT-WHITE-5L"], group: "TRADE", minQuantity: 2);
        var bulkScrews = Promotion("BULK-SCREWS", "Bulk screws", DiscountType.Percentage, 8m, -20, 40, false, products: ["FS-SCREW-100"], minQuantity: 200);

        // Scheduled, ended, cancelled and draft.
        var summerPaint = Promotion("SUMMER-PAINT", "Summer paint sale", DiscountType.Percentage, 20m, 10, 40, true, category: "PAINT");
        var winter = Promotion("WINTER-SALE", "Winter sale", DiscountType.Percentage, 12m, -60, -40, false);
        var clearance = Promotion("SAW-CLEARANCE", "Saw clearance", DiscountType.Percentage, 30m, -14, 14, true, products: ["TL-SAW"]);
        var brushes = Promotion("BRUSH-2", "Brush offer", DiscountType.FixedAmount, 2.00m, 0, 30, false, products: ["PT-BRUSH"]);

        var promotions = new List<Promotion>();
        foreach (var promotion in new[] { springTools, gloves, safety, sawDrill, tradePaint, bulkScrews, summerPaint, winter, clearance, brushes })
        {
            promotions.Add(new Promotion(promotion.Code, promotion.Terms, At(promotion.Terms.StartsOn.DayNumber - _today.DayNumber - 10)));
        }

        var byCode = promotions.ToDictionary(p => p.Code);
        foreach (var code in new[] { "SPRING-TOOLS", "GLOVES-050", "SAFETY-15", "SAW-DRILL-5", "TRADE-PAINT", "BULK-SCREWS", "SAW-CLEARANCE" })
        {
            var starts = byCode[code].StartsOn.DayNumber - _today.DayNumber;
            byCode[code].Activate(_today.AddDays(starts), "user2", At(starts));
        }

        byCode["SUMMER-PAINT"].Activate(_today, "user2", At(-1));
        byCode["WINTER-SALE"].Activate(_today.AddDays(-61), "user2", At(-61));
        byCode["WINTER-SALE"].Start(_today.AddDays(-60), At(-60));
        byCode["WINTER-SALE"].End(_today.AddDays(-39), At(-39));
        byCode["SAW-CLEARANCE"].Cancel("user3", "Stock sold out", At(-2));

        db.Promotions.AddRange(promotions);
        await db.SaveChangesAsync(cancellationToken);
    }

    private PriceList List(string code, string name, string? group, int from, int? to) => new(
        code,
        name,
        group is null ? null : _groups[group].Id,
        new ValidityPeriod(_today.AddDays(from), to is { } end ? _today.AddDays(end) : null),
        At(from - 5));

    private void Prices(PriceList list, params (string Sku, decimal Price)[] prices)
    {
        foreach (var (sku, price) in prices)
        {
            list.SetEntry(_products[sku].Id, price, []);
        }
    }

    private void Prices(PriceList list, params (string Sku, decimal Price, VolumeBreak[] Breaks)[] prices)
    {
        foreach (var (sku, price, breaks) in prices)
        {
            list.SetEntry(_products[sku].Id, price, breaks);
        }
    }

    private (string Code, PromotionTerms Terms) Promotion(
        string code,
        string name,
        DiscountType type,
        decimal value,
        int starts,
        int ends,
        bool exclusive,
        string? category = null,
        string[]? products = null,
        string? group = null,
        int minQuantity = 1)
    {
        var target = category is not null ? PromotionTarget.Category : products is not null ? PromotionTarget.Products : PromotionTarget.AllProducts;
        return (code, new PromotionTerms(
            name,
            type,
            value,
            _today.AddDays(starts),
            _today.AddDays(ends),
            exclusive,
            target,
            category is null ? null : _categories[category].Id,
            products?.Select(sku => _products[sku].Id).ToList(),
            group is null ? null : _groups[group].Id,
            minQuantity));
    }

    private DateTimeOffset At(int days) => _today.AddDays(days).StartOfDayUtc().AddHours(9);
}
