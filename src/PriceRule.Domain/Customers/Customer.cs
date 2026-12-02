using PriceRule.Domain.Common;

namespace PriceRule.Domain.Customers;

public sealed class Customer : AggregateRoot
{
    public const string EntityName = "Customer";
    public const int NumberMaxLength = 20;
    public const int NameMaxLength = 150;

    private Customer()
    {
    }

    public Customer(string number, string name, int? customerGroupId, DateTimeOffset now)
    {
        Number = Guard.Code(number, "Customer number", NumberMaxLength);
        Update(name, customerGroupId);
        IsActive = true;
        CreatedAt = now;
    }

    public string Number { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    /// <summary>The group the customer is priced with, if any.</summary>
    public int? CustomerGroupId { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public void Update(string name, int? customerGroupId)
    {
        Name = Guard.Text(name, "Name", NameMaxLength);
        CustomerGroupId = customerGroupId;
    }

    public void Deactivate()
    {
        if (!IsActive)
        {
            throw new BusinessRuleException("customer_already_inactive", $"Customer {Number} is already inactive.");
        }

        IsActive = false;
    }

    public void Activate()
    {
        if (IsActive)
        {
            throw new BusinessRuleException("customer_already_active", $"Customer {Number} is already active.");
        }

        IsActive = true;
    }

    public void EnsureActive()
    {
        if (!IsActive)
        {
            throw new BusinessRuleException("customer_inactive", $"Customer {Number} is inactive and cannot be quoted.");
        }
    }
}
