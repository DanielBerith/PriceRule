using PriceRule.Domain.Common;

namespace PriceRule.Domain.Catalogue;

public sealed record ProductDetails(string Name, int CategoryId, decimal BasePrice);

/// <summary>
/// Something that can be sold. Its base price is the price of last resort, used when no price list or customer
/// price covers it.
/// </summary>
public sealed class Product : AggregateRoot
{
    public const string EntityName = "Product";
    public const int SkuMaxLength = 30;
    public const int NameMaxLength = 150;

    private Product()
    {
    }

    public Product(string sku, ProductDetails details, DateTimeOffset now)
    {
        Sku = Guard.Code(sku, "SKU", SkuMaxLength);
        Apply(details);
        IsActive = true;
        CreatedAt = now;
    }

    public string Sku { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public int CategoryId { get; private set; }

    public decimal BasePrice { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public void Update(ProductDetails details) => Apply(details);

    public void Deactivate()
    {
        if (!IsActive)
        {
            throw new BusinessRuleException("product_already_inactive", $"Product {Sku} is already inactive.");
        }

        IsActive = false;
    }

    public void Activate()
    {
        if (IsActive)
        {
            throw new BusinessRuleException("product_already_active", $"Product {Sku} is already active.");
        }

        IsActive = true;
    }

    public void EnsureActive()
    {
        if (!IsActive)
        {
            throw new BusinessRuleException("product_inactive", $"Product {Sku} is inactive and cannot be priced.");
        }
    }

    private void Apply(ProductDetails details)
    {
        Name = Guard.Text(details.Name, "Name", NameMaxLength);
        CategoryId = details.CategoryId;
        BasePrice = Money.Price(details.BasePrice, "The base price");
    }
}
