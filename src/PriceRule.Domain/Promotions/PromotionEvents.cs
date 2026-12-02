using PriceRule.Domain.Common;

namespace PriceRule.Domain.Promotions;

public sealed record PromotionStarted(
    int PromotionId,
    string Code,
    DateOnly StartsOn,
    DateOnly EndsOn,
    DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>Raised when a running promotion passes its last day, or is cancelled while running.</summary>
public sealed record PromotionEnded(
    int PromotionId,
    string Code,
    DateOnly EndsOn,
    bool WasCancelled,
    DateTimeOffset OccurredAt) : IDomainEvent;
