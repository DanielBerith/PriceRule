using PriceRule.Domain.Common;

namespace PriceRule.Domain.PriceLists;

public sealed record PriceListActivated(
    int PriceListId,
    string Code,
    int? CustomerGroupId,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    string ActivatedBy,
    DateTimeOffset OccurredAt) : IDomainEvent;
