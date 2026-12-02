using PriceRule.Domain.Auditing;
using PriceRule.Domain.Common;

namespace PriceRule.Domain.PriceLists;

public enum PriceListStatus
{
    Draft,
    Active,
    Archived,
}

/// <summary>
/// Prices for a period, either for every customer (a general list) or for one customer group. Prices are set
/// while the list is a draft; once active it is used for every date in its period. Two active lists for the
/// same customers never overlap, so on any date at most one general list and one list per group apply.
/// </summary>
public sealed class PriceList : AggregateRoot
{
    public const string EntityName = "Price list";
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 100;
    public const int MaxEntries = 500;

    public static readonly StatusTransitions<PriceListStatus> Transitions = new StatusTransitions<PriceListStatus>(EntityName)
        .Allow(PriceListStatus.Draft, PriceListStatus.Active, PriceListStatus.Archived)
        .Allow(PriceListStatus.Active, PriceListStatus.Archived);

    private readonly List<PriceListEntry> _entries = [];

    private PriceList()
    {
    }

    public PriceList(string code, string name, int? customerGroupId, ValidityPeriod period, DateTimeOffset now)
    {
        Code = Guard.Code(code, "Code", CodeMaxLength);
        Apply(name, customerGroupId, period);
        Status = PriceListStatus.Draft;
        CreatedAt = now;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    /// <summary>The group the list is for; a list without a group is the general list for every customer.</summary>
    public int? CustomerGroupId { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    public DateOnly? ValidTo { get; private set; }

    public PriceListStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string? ActivatedBy { get; private set; }

    public DateTimeOffset? ActivatedAt { get; private set; }

    public DateTimeOffset? ArchivedAt { get; private set; }

    public IReadOnlyList<PriceListEntry> Entries => _entries;

    public ValidityPeriod Period => new(ValidFrom, ValidTo);

    public bool IsGeneral => CustomerGroupId is null;

    public IReadOnlyList<PriceListStatus> AllowedTransitions => Transitions.AllowedFrom(Status);

    /// <summary>Whether the list is active and its period includes the date.</summary>
    public bool IsInForceOn(DateOnly date) => Status == PriceListStatus.Active && Period.Contains(date);

    public PriceListEntry? EntryFor(int productId) => _entries.FirstOrDefault(e => e.ProductId == productId);

    public void Update(string name, int? customerGroupId, ValidityPeriod period)
    {
        EnsureDraft();
        Apply(name, customerGroupId, period);
    }

    /// <summary>Sets the price of a product, replacing any price it had on this list.</summary>
    public void SetEntry(int productId, decimal unitPrice, IEnumerable<VolumeBreak> breaks)
    {
        EnsureDraft();
        if (EntryFor(productId) is { } existing)
        {
            existing.Change(unitPrice, breaks);
            return;
        }

        if (_entries.Count >= MaxEntries)
        {
            throw new BusinessRuleException("too_many_entries", $"A price list can hold at most {MaxEntries} prices.");
        }

        _entries.Add(new PriceListEntry(productId, unitPrice, breaks));
    }

    public void RemoveEntry(int productId)
    {
        EnsureDraft();
        var entry = EntryFor(productId)
            ?? throw new BusinessRuleException("entry_not_found", $"Price list {Code} has no price for product {productId}.");
        _entries.Remove(entry);
    }

    /// <summary>
    /// Puts the list into use. It needs at least one price, must not have ended, and must not overlap another
    /// active list for the same customers.
    /// </summary>
    public void Activate(IEnumerable<PriceList> activeLists, DateOnly today, string activatedBy, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, PriceListStatus.Active);
        if (_entries.Count == 0)
        {
            throw new BusinessRuleException("price_list_empty", $"Price list {Code} has no prices and cannot be activated.");
        }

        if (Period.HasEndedBefore(today))
        {
            throw new BusinessRuleException("price_list_expired", $"Price list {Code} applies {Period} and cannot be activated any more.");
        }

        var clash = activeLists
            .Where(l => !l.IsSameAs(this) && l.Status == PriceListStatus.Active && l.CustomerGroupId == CustomerGroupId && l.Period.Overlaps(Period))
            .OrderBy(l => l.ValidFrom)
            .FirstOrDefault();
        if (clash is not null)
        {
            throw new BusinessRuleException(
                "price_list_overlap",
                $"Price list {Code} overlaps active price list {clash.Code}, which applies {clash.Period}.");
        }

        Status = PriceListStatus.Active;
        ActivatedBy = Guard.Text(activatedBy, "Activated by", AuditEntry.ActorMaxLength);
        ActivatedAt = now;
        Raise(() => new PriceListActivated(Id, Code, CustomerGroupId, ValidFrom, ValidTo, activatedBy, now));
    }

    /// <summary>Brings the end of an active list forward, for example to make room for the next list.</summary>
    public void EndOn(DateOnly validTo, DateOnly today)
    {
        if (Status != PriceListStatus.Active)
        {
            throw new BusinessRuleException("price_list_not_active", $"Price list {Code} is {Status}; only an active list can be ended.");
        }

        if (validTo < today)
        {
            throw new BusinessRuleException("end_in_past", "The end date cannot be before today.");
        }

        if (ValidTo is { } current && validTo >= current)
        {
            throw new BusinessRuleException("end_not_earlier", $"The end date can only be brought forward; it is {current:yyyy-MM-dd}.");
        }

        ValidTo = new ValidityPeriod(ValidFrom, validTo).To;
    }

    public void Archive(DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, PriceListStatus.Archived);
        Status = PriceListStatus.Archived;
        ArchivedAt = now;
    }

    /// <summary>A new draft for the same customers with the same prices, for preparing the next price change.</summary>
    public PriceList CopyAs(string code, string name, ValidityPeriod period, DateTimeOffset now)
    {
        var copy = new PriceList(code, name, CustomerGroupId, period, now);
        foreach (var entry in _entries)
        {
            copy._entries.Add(new PriceListEntry(entry.ProductId, entry.UnitPrice, entry.Breaks));
        }

        return copy;
    }

    private void EnsureDraft()
    {
        if (Status != PriceListStatus.Draft)
        {
            throw new BusinessRuleException("price_list_not_draft", $"Price list {Code} is {Status}; only a draft can be changed.");
        }
    }

    private void Apply(string name, int? customerGroupId, ValidityPeriod period)
    {
        Name = Guard.Text(name, "Name", NameMaxLength);
        CustomerGroupId = customerGroupId;
        ValidFrom = period.From;
        ValidTo = period.To;
    }
}
