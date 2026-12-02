using System.Collections.Concurrent;
using PriceRule.Application.Abstractions;
using PriceRule.Domain.Common;
using PriceRule.Domain.PriceLists;
using PriceRule.Domain.Promotions;

namespace PriceRule.IntegrationTests.Infrastructure;

/// <summary>Stands in for the future event subscribers and remembers what was dispatched.</summary>
public sealed class RecordingEventHandler :
    IDomainEventHandler<PriceListActivated>,
    IDomainEventHandler<PromotionStarted>,
    IDomainEventHandler<PromotionEnded>
{
    private readonly ConcurrentQueue<IDomainEvent> _events = new();

    public IReadOnlyList<T> Received<T>()
        where T : IDomainEvent =>
        _events.OfType<T>().ToList();

    public Task HandleAsync(PriceListActivated domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    public Task HandleAsync(PromotionStarted domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    public Task HandleAsync(PromotionEnded domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    private Task Record(IDomainEvent domainEvent)
    {
        _events.Enqueue(domainEvent);
        return Task.CompletedTask;
    }
}
