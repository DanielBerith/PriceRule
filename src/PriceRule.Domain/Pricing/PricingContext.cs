using System.Globalization;
using PriceRule.Domain.Customers;
using PriceRule.Domain.PriceLists;
using PriceRule.Domain.Promotions;

namespace PriceRule.Domain.Pricing;

/// <summary>
/// Everything a quote needs for one customer on one date: the customer and their group, their agreed prices,
/// the price lists in force and the promotions that could apply. Without a customer only the general price
/// list, base prices and promotions open to every customer are used. The group and category codes name the
/// groups and categories that promotions are limited to in the explanations.
/// </summary>
public sealed record PricingContext(
    DateOnly Date,
    Customer? Customer,
    CustomerGroup? Group,
    IReadOnlyList<CustomerPrice> CustomerPrices,
    PriceList? GroupList,
    PriceList? GeneralList,
    IReadOnlyList<Promotion> Promotions,
    IReadOnlyDictionary<int, string> GroupCodes,
    IReadOnlyDictionary<int, string> CategoryCodes)
{
    public static PricingContext Anonymous(DateOnly date, PriceList? generalList, IReadOnlyList<Promotion> promotions) =>
        new(date, null, null, [], null, generalList, promotions, new Dictionary<int, string>(), new Dictionary<int, string>());

    public string GroupCode(int groupId) => GroupCodes.TryGetValue(groupId, out var code) ? code : groupId.ToString(CultureInfo.InvariantCulture);

    public string CategoryCode(int categoryId) => CategoryCodes.TryGetValue(categoryId, out var code) ? code : categoryId.ToString(CultureInfo.InvariantCulture);
}
