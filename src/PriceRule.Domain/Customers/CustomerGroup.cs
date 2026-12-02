using PriceRule.Domain.Common;

namespace PriceRule.Domain.Customers;

/// <summary>Customers priced alike, such as trade or wholesale; a group can have its own price list and promotions.</summary>
public sealed class CustomerGroup : Entity
{
    public const string EntityName = "Customer group";
    public const int CodeMaxLength = 20;
    public const int NameMaxLength = 100;

    private CustomerGroup()
    {
    }

    public CustomerGroup(string code, string name, DateTimeOffset now)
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
