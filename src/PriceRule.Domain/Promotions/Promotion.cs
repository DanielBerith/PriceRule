using System.Globalization;
using PriceRule.Domain.Auditing;
using PriceRule.Domain.Common;

namespace PriceRule.Domain.Promotions;

public enum PromotionStatus
{
    Draft,
    Scheduled,
    Running,
    Ended,
    Cancelled,
}

/// <summary>
/// A discount for a date range on all products, a category or chosen products, optionally only for one customer
/// group and from a minimum quantity per line. A combinable promotion stacks with other combinable ones; an
/// exclusive promotion is only ever applied on its own.
/// </summary>
public sealed class Promotion : AggregateRoot
{
    public const string EntityName = "Promotion";
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 150;
    public const int ReasonMaxLength = 500;
    public const int MaxSpanDays = 366;
    public const int MaxProducts = 100;
    public const int MaxMinQuantity = 10_000;
    public const decimal MaxPercentage = 100m;

    public static readonly StatusTransitions<PromotionStatus> Transitions = new StatusTransitions<PromotionStatus>(EntityName)
        .Allow(PromotionStatus.Draft, PromotionStatus.Scheduled, PromotionStatus.Running, PromotionStatus.Cancelled)
        .Allow(PromotionStatus.Scheduled, PromotionStatus.Running, PromotionStatus.Cancelled)
        .Allow(PromotionStatus.Running, PromotionStatus.Ended, PromotionStatus.Cancelled);

    private Promotion()
    {
    }

    public Promotion(string code, PromotionTerms terms, DateTimeOffset now)
    {
        Code = Guard.Code(code, "Code", CodeMaxLength);
        Apply(terms);
        Status = PromotionStatus.Draft;
        CreatedAt = now;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public DiscountType DiscountType { get; private set; }

    public decimal Value { get; private set; }

    public DateOnly StartsOn { get; private set; }

    public DateOnly EndsOn { get; private set; }

    public bool IsExclusive { get; private set; }

    public PromotionTarget Target { get; private set; }

    public int? CategoryId { get; private set; }

    public int[] ProductIds { get; private set; } = [];

    public int? CustomerGroupId { get; private set; }

    /// <summary>The fewest units an order line needs for the promotion to apply.</summary>
    public int MinQuantity { get; private set; }

    public PromotionStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string? ActivatedBy { get; private set; }

    public DateTimeOffset? ActivatedAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? EndedAt { get; private set; }

    public string? CancelledBy { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancellationReason { get; private set; }

    public IReadOnlyList<PromotionStatus> AllowedTransitions => Transitions.AllowedFrom(Status);

    public void Update(PromotionTerms terms)
    {
        if (Status != PromotionStatus.Draft)
        {
            throw new BusinessRuleException("promotion_not_draft", $"Promotion {Code} is {Status}; only a draft can be changed.");
        }

        Apply(terms);
    }

    /// <summary>Publishes the promotion: it runs straight away if its first day has come, otherwise it is scheduled.</summary>
    public void Activate(DateOnly today, string activatedBy, DateTimeOffset now)
    {
        var next = StartsOn <= today ? PromotionStatus.Running : PromotionStatus.Scheduled;
        Transitions.EnsureCanTransition(Status, next);
        if (EndsOn < today)
        {
            throw new BusinessRuleException("promotion_expired", $"Promotion {Code} ended on {EndsOn:yyyy-MM-dd} and cannot be activated.");
        }

        ActivatedBy = Guard.Text(activatedBy, "Activated by", AuditEntry.ActorMaxLength);
        ActivatedAt = now;
        if (next == PromotionStatus.Running)
        {
            StartRunning(now);
        }
        else
        {
            Status = PromotionStatus.Scheduled;
        }
    }

    /// <summary>Starts a scheduled promotion once its first day has come.</summary>
    public void Start(DateOnly today, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, PromotionStatus.Running);
        if (StartsOn > today)
        {
            throw new BusinessRuleException("promotion_not_due", $"Promotion {Code} starts on {StartsOn:yyyy-MM-dd}.");
        }

        StartRunning(now);
    }

    /// <summary>Ends a running promotion once its last day has passed.</summary>
    public void End(DateOnly today, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, PromotionStatus.Ended);
        if (EndsOn >= today)
        {
            throw new BusinessRuleException("promotion_still_running", $"Promotion {Code} runs until {EndsOn:yyyy-MM-dd}.");
        }

        Status = PromotionStatus.Ended;
        EndedAt = now;
        Raise(() => new PromotionEnded(Id, Code, EndsOn, false, now));
    }

    public void Cancel(string cancelledBy, string? reason, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, PromotionStatus.Cancelled);
        var wasRunning = Status == PromotionStatus.Running;
        Status = PromotionStatus.Cancelled;
        CancelledBy = Guard.Text(cancelledBy, "Cancelled by", AuditEntry.ActorMaxLength);
        CancelledAt = now;
        CancellationReason = Guard.OptionalText(reason, "Reason", ReasonMaxLength);
        if (wasRunning)
        {
            EndedAt = now;
            Raise(() => new PromotionEnded(Id, Code, EndsOn, true, now));
        }
    }

    /// <summary>
    /// Whether the promotion gives its discount on a date: it has been published, was not cancelled, and the date
    /// is within its range. The status catches up with the dates once a day, so the dates decide.
    /// </summary>
    public bool AppliesOn(DateOnly date) =>
        Status is PromotionStatus.Scheduled or PromotionStatus.Running or PromotionStatus.Ended
        && StartsOn <= date
        && date <= EndsOn;

    public bool Targets(int productId, int categoryId) => Target switch
    {
        PromotionTarget.AllProducts => true,
        PromotionTarget.Category => CategoryId == categoryId,
        _ => ProductIds.Contains(productId),
    };

    public bool IsFor(int? customerGroupId) => CustomerGroupId is null || CustomerGroupId == customerGroupId;

    /// <summary>The discount on one unit at <paramref name="unitPrice"/>, never more than the price itself.</summary>
    public decimal DiscountOn(decimal unitPrice)
    {
        var discount = DiscountType == DiscountType.Percentage ? Money.Round(unitPrice * Value / 100m) : Value;
        return Math.Min(discount, unitPrice);
    }

    public string Describe() => DiscountType == DiscountType.Percentage
        ? string.Create(CultureInfo.InvariantCulture, $"{Value:0.##}% off")
        : $"{Money.Format(Value)} off each unit";

    private void StartRunning(DateTimeOffset now)
    {
        Status = PromotionStatus.Running;
        StartedAt = now;
        Raise(() => new PromotionStarted(Id, Code, StartsOn, EndsOn, now));
    }

    private void Apply(PromotionTerms terms)
    {
        if (!Enum.IsDefined(terms.DiscountType) || !Enum.IsDefined(terms.Target))
        {
            throw new BusinessRuleException("invalid_promotion", "The discount type or target is not valid.");
        }

        var value = terms.DiscountType == DiscountType.Percentage
            ? Percentage(terms.Value)
            : Money.Price(terms.Value, "The discount");
        if (terms.EndsOn < terms.StartsOn)
        {
            throw new BusinessRuleException("invalid_validity", "The end date cannot be before the start date.");
        }

        if (terms.EndsOn.DayNumber - terms.StartsOn.DayNumber + 1 > MaxSpanDays)
        {
            throw new BusinessRuleException("promotion_too_long", $"A promotion can run for at most {MaxSpanDays} days.");
        }

        var products = (terms.ProductIds ?? []).ToArray();
        switch (terms.Target)
        {
            case PromotionTarget.AllProducts when terms.CategoryId is not null || products.Length > 0:
                throw new BusinessRuleException("invalid_target", "A promotion on all products cannot name a category or products.");
            case PromotionTarget.Category when terms.CategoryId is null || products.Length > 0:
                throw new BusinessRuleException("invalid_target", "A promotion on a category names the category and no products.");
            case PromotionTarget.Products when products.Length == 0 || products.Length > MaxProducts || terms.CategoryId is not null:
                throw new BusinessRuleException("invalid_target", $"A promotion on products names between 1 and {MaxProducts} products and no category.");
        }

        if (products.Distinct().Count() != products.Length)
        {
            throw new BusinessRuleException("invalid_target", "A product can only be named once.");
        }

        Name = Guard.Text(terms.Name, "Name", NameMaxLength);
        DiscountType = terms.DiscountType;
        Value = value;
        StartsOn = terms.StartsOn;
        EndsOn = terms.EndsOn;
        IsExclusive = terms.IsExclusive;
        Target = terms.Target;
        CategoryId = terms.CategoryId;
        ProductIds = [.. products.Order()];
        CustomerGroupId = terms.CustomerGroupId;
        MinQuantity = Guard.Range(terms.MinQuantity, "The minimum quantity", 1, MaxMinQuantity);
    }

    private static decimal Percentage(decimal value)
    {
        if (value <= 0 || value > MaxPercentage || Money.Round(value) != value)
        {
            throw new BusinessRuleException("invalid_percentage", $"A percentage must be more than 0 and at most {MaxPercentage:0}, with at most 2 decimals.");
        }

        return value;
    }
}
