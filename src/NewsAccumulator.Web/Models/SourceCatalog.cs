using NewsAccumulator.Web.Services;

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

    /// <summary>
    /// The source with this id, or the one that took it over (<see cref="SourceDefinition.FormerIds"/>), so articles
    /// stored under a merged outlet's old id still show under the merged outlet.
    /// </summary>
    public SourceDefinition? FindSource(string id) =>
        Sources.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
        ?? Sources.FirstOrDefault(s => s.FormerIds?.Contains(id, StringComparer.OrdinalIgnoreCase) == true);

    public OwnerGroup? FindOwner(string key) =>
        Owners.FirstOrDefault(o => o.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Owners we list but can't read: they have outlets in the catalogue, none of them enabled (e.g. News Corp, whose
    /// sites block feed readers). Shown as "not tracked" so their absence isn't read as "didn't cover it".
    /// </summary>
    public IEnumerable<OwnerGroup> UntrackedOwners =>
        Owners.Where(o => o.Profile && Sources.Any(s => s.Owner == o.Key) && !EnabledSources.Any(s => s.Owner == o.Key));

    /// <summary>Owners that have at least one enabled feed, in catalogue order.</summary>
    public IEnumerable<OwnerGroup> ActiveOwners =>
        Owners.Where(o => EnabledSources.Any(s => s.Owner == o.Key));

    /// <summary>Location filter options: Nationwide, then each state or territory that has an enabled source.</summary>
    public IEnumerable<string> ActiveLocationKeys =>
        new[] { Locations.NationwideKey }.Concat(Locations.States.Where(st => EnabledSources.Any(s => s.ServesLocation(st))));

    /// <summary>
    /// The location check: every source must say where it is relevant. Nationwide sources list no states and use
    /// the Nationwide label; every other source names its area and lists valid state codes. Returns the problems found.
    /// </summary>
    private static bool IsWebUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps;

    public IReadOnlyList<string> Validate(int? retentionHours = null)
    {
        var errors = new List<string>();
        foreach (var s in Sources)
        {
            var name = string.IsNullOrEmpty(s.Id) ? s.Name : s.Id;
            if (FindOwner(s.Owner) is null)
                errors.Add($"{name}: owner '{s.Owner}' is not in the Owners list.");
            if (string.IsNullOrWhiteSpace(s.Location))
                errors.Add($"{name}: Location is missing.");
            foreach (var st in s.States.Where(st => !Locations.States.Contains(st)))
                errors.Add($"{name}: '{st}' is not a state or territory code ({string.Join(", ", Locations.States)}).");
            if (s.IsNationwide && s.Location != Locations.Nationwide)
                errors.Add($"{name}: Location is '{s.Location}' but no States are listed. List its States, or set Location to '{Locations.Nationwide}'.");
            if (!s.IsNationwide && s.Location == Locations.Nationwide)
                errors.Add($"{name}: Location is '{Locations.Nationwide}' but States are listed. Remove the States, or name the area it serves.");
            if (s.WindowHours is <= 0)
                errors.Add($"{name}: WindowHours must be positive.");
            if (s.WindowHours > retentionHours)
                errors.Add($"{name}: WindowHours ({s.WindowHours}) is longer than articles are kept ({retentionHours} hours, Polling:RetentionDays).");
            if (s.Latitude.HasValue != s.Longitude.HasValue)
                errors.Add($"{name}: give both Latitude and Longitude, or neither.");
            if (s.Point is not null && s.IsNationwide)
                errors.Add($"{name}: nationwide outlets have no home town; remove Latitude/Longitude.");
            if (s.Point is { } q && (q.Latitude is < -44 or > -9 || q.Longitude is < 112 or > 155))
                errors.Add($"{name}: Latitude/Longitude ({q.Latitude}, {q.Longitude}) is outside Australia. Latitude is negative, e.g. -36.76, 144.28.");
        }
        foreach (var o in Owners)
        {
            if (!string.IsNullOrWhiteSpace(o.About) && !IsWebUrl(o.AboutSource))
                errors.Add($"owner {o.Key}: About is quoted from the organisation, so AboutSource must be the https URL it came from.");
            if (o.Website is not null && !IsWebUrl(o.Website))
                errors.Add($"owner {o.Key}: Website must be an https URL.");
        }
        foreach (var dup in Sources.GroupBy(s => s.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            errors.Add($"Source id '{dup.Key}' is used more than once.");
        // Merged outlets: a former id can't still be in use, or belong to two outlets; extra feeds must be web URLs.
        var ids = Sources.Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var s in Sources)
        {
            foreach (var former in s.FormerIds ?? [])
                if (ids.Contains(former))
                    errors.Add($"{s.Id}: former id '{former}' is still used by another source.");
            foreach (var url in s.ExtraFeedUrls ?? [])
                if (!IsWebUrl(url))
                    errors.Add($"{s.Id}: extra feed '{url}' must be an https URL.");
        }
        foreach (var dup in Sources.SelectMany(s => s.FormerIds ?? []).GroupBy(x => x, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            errors.Add($"Former id '{dup.Key}' is claimed by more than one source.");
        return errors;
    }
}

/// <summary>Location keys used by sources.json and the front-page filter.</summary>
public static class Locations
{
    public const string Nationwide = "Nationwide";
    public const string NationwideKey = "nationwide";

    /// <summary>States and territories, in the order the filter lists them.</summary>
    public static readonly IReadOnlyList<string> States = ["ACT", "NSW", "NT", "QLD", "SA", "TAS", "VIC", "WA"];

    public static string? Normalise(string? key) =>
        key is null ? null
        : key.Equals(NationwideKey, StringComparison.OrdinalIgnoreCase) ? NationwideKey
        : States.FirstOrDefault(s => s.Equals(key, StringComparison.OrdinalIgnoreCase));

    public static string DisplayName(string key) => key == NationwideKey ? Nationwide : key;
}

public sealed class OwnerGroup
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Colour { get; set; } = "#868e96";
    public string Description { get; set; } = "";

    /// <summary>The organisation's own site, linked from its profile page.</summary>
    public string? Website { get; set; }

    /// <summary>
    /// The organisation's description of itself, quoted word for word from <see cref="AboutSource"/>.
    /// Leave empty rather than paraphrase; the profile then shows <see cref="Description"/> as our own summary.
    /// </summary>
    public string? About { get; set; }
    public string? AboutSource { get; set; }

    /// <summary>Whether the owner gets a profile page. Off for the catch-all "Independent" group.</summary>
    public bool Profile { get; set; } = true;

    /// <summary>
    /// Text the owner's sites carry (e.g. "Australian Community Media"), used by the daily ownership check to
    /// confirm each outlet still belongs to this owner. Case-insensitive.
    /// </summary>
    public List<string> OwnershipMarkers { get; set; } = [];

    /// <summary>Why none of this owner's outlets can be read, shown wherever it's marked "not tracked".</summary>
    public string? UntrackedReason { get; set; }

    /// <summary>The reason, or a general one.</summary>
    public string UntrackedText => UntrackedReason ?? $"None of {Name}'s outlets can be read automatically, so we can't see what it covers.";
}

public sealed class SourceDefinition
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Owner { get; set; } = "";
    /// <summary>
    /// Where the publication is relevant: "Nationwide", or the area it serves, e.g. "Bendigo &amp; Central Victoria".
    /// </summary>
    public string Location { get; set; } = "";

    /// <summary>State/territory codes the publication serves. Empty for nationwide outlets.</summary>
    public List<string> States { get; set; } = [];

    public bool IsNationwide => States.Count == 0;

    /// <summary>Where the outlet is based (its home town). Local outlets only; used to promote news near the reader.</summary>
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    public GeoPoint? Point =>
        Latitude is { } lat && Longitude is { } lon ? new(lat, lon) : null;

    /// <summary>True if the outlet is relevant to the given location key ("nationwide" or a state code).</summary>
    public bool ServesLocation(string key) =>
        key.Equals(Locations.NationwideKey, StringComparison.OrdinalIgnoreCase)
            ? IsNationwide
            : States.Contains(key, StringComparer.OrdinalIgnoreCase);
    public string FeedUrl { get; set; } = "";

    /// <summary>
    /// More feeds from the same outlet (e.g. SBS's top stories and its Australia section), read as one outlet.
    /// An article in several of its feeds is stored once.
    /// </summary>
    public List<string>? ExtraFeedUrls { get; set; }

    /// <summary>Every feed this outlet is read from: <see cref="FeedUrl"/>, then <see cref="ExtraFeedUrls"/>.</summary>
    public IEnumerable<string> AllFeedUrls => ExtraFeedUrls is { Count: > 0 } extra ? [FeedUrl, .. extra] : [FeedUrl];

    /// <summary>Ids this outlet used to have (e.g. before two outlets were merged), so their stored articles stay with it.</summary>
    public List<string>? FormerIds { get; set; }
    public bool Enabled { get; set; } = true;
    public string? Note { get; set; }

    /// <summary>
    /// How long this outlet's articles stay on the site, if not the default (Stories:WindowHours). Used for slow
    /// outlets that publish a few pieces a week, so their stories don't vanish within a day or two.
    /// </summary>
    public int? WindowHours { get; set; }

    /// <summary>Markers for this outlet's owner, if not the owner group's (for the mixed "Independent" group).</summary>
    public List<string>? OwnershipMarkers { get; set; }

    /// <summary>
    /// Whether the daily ownership check visits this outlet's site. Off for outlets listed only so their ownership is
    /// visible, whose terms don't allow automated access (e.g. 9News).
    /// </summary>
    public bool CheckOwnership { get; set; } = true;

    /// <summary>The page the ownership check loads, if not the home page of the feed's site.</summary>
    public string? SiteUrl { get; set; }

    /// <summary>Most of the outlet's stories need a subscription (checked against the publisher's own isAccessibleForFree markup).</summary>
    public bool Paywalled { get; set; }
}
