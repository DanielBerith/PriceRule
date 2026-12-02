using PriceRule.Application.Abstractions;
using PriceRule.Application.Common;
using PriceRule.Domain.Common;
using PriceRule.Domain.Customers;
using Microsoft.EntityFrameworkCore;

namespace PriceRule.Application.Customers;

public sealed record CustomerDto(
    int Id,
    string Number,
    string Name,
    int? CustomerGroupId,
    string? CustomerGroupCode,
    bool IsActive,
    DateTimeOffset CreatedAt);

public sealed record CreateCustomerRequest(string? Number, string? Name, int? CustomerGroupId);

public sealed record UpdateCustomerRequest(string? Name, int? CustomerGroupId);

public sealed record CustomerQuery(
    string? Search = null,
    int? CustomerGroupId = null,
    bool? HasGroup = null,
    bool? IsActive = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

public sealed class CustomerService(IAppDbContext db, TimeProvider timeProvider)
{
    public static ValidationResult Validate(CreateCustomerRequest request) => new ValidationBuilder()
        .Code(request.Number, "number", Customer.NumberMaxLength)
        .Required(request.Name, "name", Customer.NameMaxLength)
        .Id(request.CustomerGroupId, "customerGroupId", required: false)
        .Build();

    public static ValidationResult Validate(UpdateCustomerRequest request) => new ValidationBuilder()
        .Required(request.Name, "name", Customer.NameMaxLength)
        .Id(request.CustomerGroupId, "customerGroupId", required: false)
        .Build();

    public static ValidationResult Validate(CustomerQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Id(query.CustomerGroupId, "customerGroupId", required: false)
        .Must(query.CustomerGroupId is null || query.HasGroup is not false, "hasGroup", "Cannot be false together with customerGroupId.")
        .Paging(query)
        .Build();

    public async Task<PagedResult<CustomerDto>> ListAsync(CustomerQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var customers = db.Customers.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            customers = customers.Where(c =>
                EF.Functions.Like(c.Number, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(c.Name, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.CustomerGroupId is { } groupId)
        {
            customers = customers.Where(c => c.CustomerGroupId == groupId);
        }

        if (query.HasGroup is { } hasGroup)
        {
            customers = customers.Where(c => (c.CustomerGroupId != null) == hasGroup);
        }

        if (query.IsActive is { } isActive)
        {
            customers = customers.Where(c => c.IsActive == isActive);
        }

        var page = await customers.OrderBy(c => c.Number).ToPagedResultAsync(query, cancellationToken);
        var groups = await GroupCodesAsync(page.Items.Select(c => c.CustomerGroupId), cancellationToken);
        return new PagedResult<CustomerDto>(page.Items.Select(c => ToDto(c, groups)).ToList(), page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<CustomerDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var customer = await db.Customers.AsNoTracking().FindRequiredAsync(id, Customer.EntityName, cancellationToken);
        return await ToDtoAsync(customer, cancellationToken);
    }

    public async Task<CustomerDto> CreateAsync(CreateCustomerRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        await EnsureGroupAsync(request.CustomerGroupId, cancellationToken);
        var customer = new Customer(request.Number!, request.Name!, request.CustomerGroupId, timeProvider.GetUtcNow());
        if (await db.Customers.AnyAsync(c => c.Number == customer.Number, cancellationToken))
        {
            throw new ConflictException($"Customer number {customer.Number} is already in use.");
        }

        db.Customers.Add(customer);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(customer, cancellationToken);
    }

    public async Task<CustomerDto> UpdateAsync(int id, UpdateCustomerRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var customer = await db.Customers.FindRequiredAsync(id, Customer.EntityName, cancellationToken);
        await EnsureGroupAsync(request.CustomerGroupId, cancellationToken);
        customer.Update(request.Name!, request.CustomerGroupId);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(customer, cancellationToken);
    }

    public Task<CustomerDto> DeactivateAsync(int id, CancellationToken cancellationToken) =>
        ChangeAsync(id, c => c.Deactivate(), cancellationToken);

    public Task<CustomerDto> ActivateAsync(int id, CancellationToken cancellationToken) =>
        ChangeAsync(id, c => c.Activate(), cancellationToken);

    private async Task<CustomerDto> ChangeAsync(int id, Action<Customer> change, CancellationToken cancellationToken)
    {
        var customer = await db.Customers.FindRequiredAsync(id, Customer.EntityName, cancellationToken);
        change(customer);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(customer, cancellationToken);
    }

    private async Task EnsureGroupAsync(int? groupId, CancellationToken cancellationToken)
    {
        if (groupId is { } id && !await db.CustomerGroups.AnyAsync(g => g.Id == id, cancellationToken))
        {
            throw new NotFoundException(CustomerGroup.EntityName, id);
        }
    }

    private async Task<Dictionary<int, string>> GroupCodesAsync(IEnumerable<int?> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.OfType<int>().Distinct().ToList();
        return await db.CustomerGroups.AsNoTracking()
            .Where(g => wanted.Contains(g.Id))
            .ToDictionaryAsync(g => g.Id, g => g.Code, cancellationToken);
    }

    private async Task<CustomerDto> ToDtoAsync(Customer customer, CancellationToken cancellationToken) =>
        ToDto(customer, await GroupCodesAsync([customer.CustomerGroupId], cancellationToken));

    private static CustomerDto ToDto(Customer customer, IReadOnlyDictionary<int, string> groups) => new(
        customer.Id,
        customer.Number,
        customer.Name,
        customer.CustomerGroupId,
        customer.CustomerGroupId is { } groupId ? groups[groupId] : null,
        customer.IsActive,
        customer.CreatedAt);
}
