using PriceRule.Domain.Auditing;
using PriceRule.Domain.Catalogue;
using PriceRule.Domain.Customers;
using PriceRule.Domain.PriceLists;
using PriceRule.Domain.Promotions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace PriceRule.Infrastructure.Persistence.Configurations;

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("Categories");
        builder.Property(c => c.Code).HasMaxLength(Category.CodeMaxLength).IsRequired();
        builder.Property(c => c.Name).HasMaxLength(Category.NameMaxLength).IsRequired();
        builder.HasIndex(c => c.Code).IsUnique();
    }
}

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("Products");
        builder.Property(p => p.Sku).HasMaxLength(Product.SkuMaxLength).IsRequired();
        builder.Property(p => p.Name).HasMaxLength(Product.NameMaxLength).IsRequired();
        builder.HasOne<Category>().WithMany().HasForeignKey(p => p.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => p.Sku).IsUnique();
    }
}

internal sealed class CustomerGroupConfiguration : IEntityTypeConfiguration<CustomerGroup>
{
    public void Configure(EntityTypeBuilder<CustomerGroup> builder)
    {
        builder.ToTable("CustomerGroups");
        builder.Property(g => g.Code).HasMaxLength(CustomerGroup.CodeMaxLength).IsRequired();
        builder.Property(g => g.Name).HasMaxLength(CustomerGroup.NameMaxLength).IsRequired();
        builder.HasIndex(g => g.Code).IsUnique();
    }
}

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("Customers");
        builder.Property(c => c.Number).HasMaxLength(Customer.NumberMaxLength).IsRequired();
        builder.Property(c => c.Name).HasMaxLength(Customer.NameMaxLength).IsRequired();
        builder.HasOne<CustomerGroup>().WithMany().HasForeignKey(c => c.CustomerGroupId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => c.Number).IsUnique();
    }
}

internal sealed class CustomerPriceConfiguration : IEntityTypeConfiguration<CustomerPrice>
{
    public void Configure(EntityTypeBuilder<CustomerPrice> builder)
    {
        builder.ToTable("CustomerPrices");
        builder.HasOne<Customer>().WithMany().HasForeignKey(p => p.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(p => p.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => new { p.CustomerId, p.ProductId, p.ValidFrom }).IsUnique();
    }
}

internal sealed class PriceListConfiguration : IEntityTypeConfiguration<PriceList>
{
    public void Configure(EntityTypeBuilder<PriceList> builder)
    {
        builder.ToTable("PriceLists");
        builder.Property(l => l.Code).HasMaxLength(PriceList.CodeMaxLength).IsRequired();
        builder.Property(l => l.Name).HasMaxLength(PriceList.NameMaxLength).IsRequired();
        builder.Property(l => l.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(l => l.ActivatedBy).HasMaxLength(AuditEntry.ActorMaxLength);
        builder.HasOne<CustomerGroup>().WithMany().HasForeignKey(l => l.CustomerGroupId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => l.Code).IsUnique();
        builder.HasIndex(l => new { l.Status, l.CustomerGroupId });
        builder.OwnsMany(l => l.Entries, entry =>
        {
            entry.ToTable("PriceListEntries");
            entry.WithOwner().HasForeignKey("PriceListId");
            entry.Property<int>("Id");
            entry.HasKey("Id");
            entry.Property(e => e.Breaks).HasJsonConversion().HasMaxLength(1000).IsRequired();
            entry.HasOne<Product>().WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);
            entry.HasIndex("PriceListId", nameof(PriceListEntry.ProductId)).IsUnique();
        });
        builder.Navigation(l => l.Entries).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class PromotionConfiguration : IEntityTypeConfiguration<Promotion>
{
    public void Configure(EntityTypeBuilder<Promotion> builder)
    {
        builder.ToTable("Promotions");
        builder.Property(p => p.Code).HasMaxLength(Promotion.CodeMaxLength).IsRequired();
        builder.Property(p => p.Name).HasMaxLength(Promotion.NameMaxLength).IsRequired();
        builder.Property(p => p.DiscountType).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.Target).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.ProductIds).HasJsonConversion().HasMaxLength(1000).IsRequired();
        builder.Property(p => p.ActivatedBy).HasMaxLength(AuditEntry.ActorMaxLength);
        builder.Property(p => p.CancelledBy).HasMaxLength(AuditEntry.ActorMaxLength);
        builder.Property(p => p.CancellationReason).HasMaxLength(Promotion.ReasonMaxLength);
        builder.HasOne<Category>().WithMany().HasForeignKey(p => p.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CustomerGroup>().WithMany().HasForeignKey(p => p.CustomerGroupId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => p.Code).IsUnique();
        builder.HasIndex(p => new { p.Status, p.StartsOn, p.EndsOn });
    }
}

internal sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("AuditEntries");
        builder.Property(e => e.EntityType).HasMaxLength(AuditEntry.EntityTypeMaxLength).IsRequired();
        builder.Property(e => e.EntityId).HasMaxLength(50).IsRequired();
        builder.Property(e => e.Action).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Summary).HasMaxLength(AuditEntry.SummaryMaxLength).IsRequired();
        builder.Property(e => e.Changes).IsRequired();
        builder.Property(e => e.Actor).HasMaxLength(AuditEntry.ActorMaxLength).IsRequired();
        builder.HasIndex(e => new { e.EntityType, e.EntityId });
        builder.HasIndex(e => e.OccurredAt);
    }
}
