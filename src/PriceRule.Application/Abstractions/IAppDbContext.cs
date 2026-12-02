using PriceRule.Domain.Auditing;
using PriceRule.Domain.Catalogue;
using PriceRule.Domain.Customers;
using PriceRule.Domain.PriceLists;
using PriceRule.Domain.Promotions;
using Microsoft.EntityFrameworkCore;

namespace PriceRule.Application.Abstractions;

public interface IAppDbContext
{
    DbSet<Category> Categories { get; }

    DbSet<Product> Products { get; }

    DbSet<CustomerGroup> CustomerGroups { get; }

    DbSet<Customer> Customers { get; }

    DbSet<CustomerPrice> CustomerPrices { get; }

    DbSet<PriceList> PriceLists { get; }

    DbSet<Promotion> Promotions { get; }

    DbSet<AuditEntry> AuditEntries { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs reads and writes that must not interleave with another request's, such as checking that no other
    /// price overlaps before saving one. The work holds the database write lock from its first read to its
    /// commit; domain events are dispatched after the commit.
    /// </summary>
    Task<T> RunExclusiveAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken);

    /// <summary>Forgets every tracked change, so a retried operation starts from what is in the database.</summary>
    void DiscardChanges();
}
