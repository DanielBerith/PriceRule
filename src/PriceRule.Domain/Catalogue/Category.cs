using PriceRule.Domain.Common;

namespace PriceRule.Domain.Catalogue;

/// <summary>A group of products, such as tools or fasteners; promotions can target a whole category.</summary>
public sealed class Category : Entity
{
    public const string EntityName = "Category";
    public const int CodeMaxLength = 20;
    public const int NameMaxLength = 100;

    private Category()
    {
    }

    public Category(string code, string name, DateTimeOffset now)
    {
        Code = Guard.Code(code, "Code", CodeMaxLength);
        Name = Guard.Text(name, "Name", NameMaxLength);
        CreatedAt = now;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public void Rename(string name) => Name = Guard.Text(name, "Name", NameMaxLength);
}
