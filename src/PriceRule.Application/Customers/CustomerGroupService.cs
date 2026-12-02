using PriceRule.Application.Abstractions;
using PriceRule.Application.Common;
using PriceRule.Domain.Customers;
using Microsoft.EntityFrameworkCore;

namespace PriceRule.Application.Customers;

public sealed record CustomerGroupDto(int Id, string Code, string Name, int CustomerCount, DateTimeOffset CreatedAt);

public sealed record CreateCustomerGroupRequest(string? Code, string? Name);

public sealed record RenameCustomerGroupRequest(string? Name);

public sealed record CustomerGroupQuery(string? Search = null, int? Page = null, int? PageSize = null) : IPagedQuery;

public sealed class CustomerGroupService(IAppDbContext db, TimeProvider timeProvider)
{
    public static ValidationResult Validate(CreateCustomerGroupRequest request) => new ValidationBuilder()
        .Code(request.Code, "code", CustomerGroup.CodeMaxLength)
        .Required(request.Name, "name", CustomerGroup.NameMaxLength)
        .Build();

    public static ValidationResult Validate(RenameCustomerGroupRequest request) => new ValidationBuilder()
        .Required(request.Name, "name", CustomerGroup.NameMaxLength)
        .Build();

    public static ValidationResult Validate(CustomerGroupQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Paging(query)
        .Build();

    public async Task<PagedResult<CustomerGroupDto>> ListAsync(CustomerGroupQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var groups = db.CustomerGroups.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            groups = groups.Where(g =>
                EF.Functions.Like(g.Code, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(g.Name, pattern, SearchPattern.EscapeCharacter));
        }

        var page = await groups.OrderBy(g => g.Code).ToPagedResultAsync(query, cancellationToken);
        var ids = page.Items.Select(g => (int?)g.Id).ToList();
        var counts = await db.Customers.AsNoTracking()
            .Where(c => ids.Contains(c.CustomerGroupId))
            .GroupBy(c => c.CustomerGroupId!.Value)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        return new PagedResult<CustomerGroupDto>(
            page.Items.Select(g => ToDto(g, counts.GetValueOrDefault(g.Id))).ToList(),
            page.Page,
            page.PageSize,
            page.TotalCount);
    }

    public async Task<CustomerGroupDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var group = await db.CustomerGroups.AsNoTracking().FindRequiredAsync(id, CustomerGroup.EntityName, cancellationToken);
        return ToDto(group, await db.Customers.CountAsync(c => c.CustomerGroupId == id, cancellationToken));
    }

    public async Task<CustomerGroupDto> CreateAsync(CreateCustomerGroupRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var group = new CustomerGroup(request.Code!, request.Name!, timeProvider.GetUtcNow());
        if (await db.CustomerGroups.AnyAsync(g => g.Code == group.Code, cancellationToken))
        {
            throw new ConflictException($"Customer group code {group.Code} is already in use.");
        }

        db.CustomerGroups.Add(group);
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(group, 0);
    }

    public async Task<CustomerGroupDto> RenameAsync(int id, RenameCustomerGroupRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var group = await db.CustomerGroups.FindRequiredAsync(id, CustomerGroup.EntityName, cancellationToken);
        group.Rename(request.Name!);
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(group, await db.Customers.CountAsync(c => c.CustomerGroupId == id, cancellationToken));
    }

    private static CustomerGroupDto ToDto(CustomerGroup group, int customerCount) =>
        new(group.Id, group.Code, group.Name, customerCount, group.CreatedAt);
}
