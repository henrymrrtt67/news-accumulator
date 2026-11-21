namespace NewsAccumulator.Web.Models;

/// <summary>
/// The list of media owners and the feeds we read, bound from sources.json.
/// Ownership is the core idea of the site: every article is tagged with the
/// group that owns the outlet that published it.
/// </summary>
public sealed class SourceCatalog
{
    public List<OwnerGroup> Owners { get; set; } = [];
    public List<SourceDefinition> Sources { get; set; } = [];

    public IEnumerable<SourceDefinition> EnabledSources => Sources.Where(s => s.Enabled);

    public SourceDefinition? FindSource(string id) =>
        Sources.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public OwnerGroup? FindOwner(string key) =>
        Owners.FirstOrDefault(o => o.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Owners that have at least one enabled feed, in catalogue order.</summary>
    public IEnumerable<OwnerGroup> ActiveOwners =>
        Owners.Where(o => EnabledSources.Any(s => s.Owner == o.Key));
}

public sealed class OwnerGroup
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Colour { get; set; } = "#868e96";
    public string Description { get; set; } = "";
}

public sealed class SourceDefinition
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Owner { get; set; } = "";
    public string Region { get; set; } = "";
    public string FeedUrl { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string? Note { get; set; }

    /// <summary>Most of the outlet's stories need a subscription (checked against the publisher's own isAccessibleForFree markup).</summary>
    public bool Paywalled { get; set; }
}
