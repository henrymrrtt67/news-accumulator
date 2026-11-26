using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Models;

namespace NewsAccumulator.Web.Services;

public sealed class OwnershipCheckOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>Local time of day to run, in <see cref="TimeZone"/>. Early morning keeps it out of reading hours.</summary>
    public string RunAt { get; set; } = "04:00";

    /// <summary>IANA time zone for <see cref="RunAt"/>.</summary>
    public string TimeZone { get; set; } = "Australia/Sydney";

    /// <summary>If the last check is older than a day when the app starts, run one soon after startup.</summary>
    public bool RunOnStartupIfStale { get; set; } = true;

    /// <summary>Delay before a startup check, so it doesn't compete with the first feed poll.</summary>
    public int StartupDelayMinutes { get; set; } = 5;

    public int MaxConcurrentChecks { get; set; } = 4;
}

/// <summary>Outcome of checking one source's site against its recorded owner.</summary>
public enum OwnershipStatus
{
    /// <summary>The site carries the recorded owner's markers.</summary>
    Confirmed,
    /// <summary>The recorded owner's markers are gone and another owner's are present: probably sold.</summary>
    Changed,
    /// <summary>The site now redirects to a different domain (often a merged or sold paper).</summary>
    Moved,
    /// <summary>The recorded owner's markers are gone and no other owner's are present.</summary>
    Unconfirmed,
    /// <summary>No markers are set for this owner or source, so only the site's own details are recorded.</summary>
    NoMarkers,
    /// <summary>The site couldn't be loaded (blocked, down, or timed out).</summary>
    Unreachable,
}

public sealed record OwnershipResult(
    string SourceId,
    OwnershipStatus Status,
    string Detail,
    DateTime CheckedUtc,
    string? FinalUrl = null,
    string? Copyright = null,
    string? Publisher = null,
    DateTime? StatusSinceUtc = null) // when the status last changed, so a long-standing result isn't mistaken for news
{
    public bool NeedsReview => Status is OwnershipStatus.Changed or OwnershipStatus.Moved or OwnershipStatus.Unconfirmed;
}

/// <summary>
/// Decides whether a page still belongs to a source's recorded owner. Pure: works on already-fetched HTML,
/// so it's tested without the network. The signals, strongest first:
/// <list type="number">
/// <item>the site redirected to another domain → Moved;</item>
/// <item>the owner's markers (e.g. ACM's "austcommunitymedia", Seven's "West Australian Newspapers") → Confirmed;</item>
/// <item>another owner's markers instead → Changed, naming who;</item>
/// <item>neither → Unconfirmed.</item>
/// </list>
/// The copyright line and the publisher named in the page's structured data are recorded either way.
/// </summary>
public static partial class OwnershipAnalyser
{
    [GeneratedRegex(@"<(script|style)\b[^>]*>.*?</\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase)] private static partial Regex ScriptOrStyle();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex Tag();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();
    // "© 2026 Name", "Copyright © 2026 Name", "© Copyright Name 2023" … up to a full stop, separator or footer link.
    // The name can't contain another ©, so an earlier mention of "Copyright" in an article doesn't swallow the footer.
    [GeneratedRegex(@"(?:©|\bCopyright\b)(?:\s*(?:©|\bCopyright\b))*\s*(?:\d{4}[–-]?\d{0,4}\s*,?\s*)?([^|·•©]{3,80}?)(?=\s*(?:\.|\||·|•|©|All rights|Terms|Privacy|ABN|$))", RegexOptions.IgnoreCase)] private static partial Regex CopyrightLine();
    [GeneratedRegex("\"publisher\"\\s*:\\s*\\{[^{}]*?\"name\"\\s*:\\s*\"([^\"]{2,80})\"")] private static partial Regex PublisherName();

    public static OwnershipResult Analyse(
        SourceDefinition source, OwnerGroup owner, IReadOnlyList<OwnerGroup> allOwners,
        Uri requested, Uri final, string html, DateTime nowUtc)
    {
        var text = WebUtility.HtmlDecode(html);
        var copyright = Copyright(html);
        var publisher = PublisherName().Match(html) is { Success: true } m ? WebUtility.HtmlDecode(m.Groups[1].Value) : null;
        OwnershipResult Result(OwnershipStatus status, string detail) =>
            new(source.Id, status, detail, nowUtc, final.ToString(), copyright, publisher);

        if (!SameSite(requested.Host, final.Host))
            return Result(OwnershipStatus.Moved, $"{Host(requested)} now redirects to {Host(final)}");

        var markers = MarkersFor(source, owner);
        if (markers.Count == 0)
            return Result(OwnershipStatus.NoMarkers, "No ownership markers set for this outlet; recorded the site's own details only");

        if (markers.FirstOrDefault(mk => text.Contains(mk, StringComparison.OrdinalIgnoreCase)) is { } found)
            return Result(OwnershipStatus.Confirmed, $"Found \"{found}\"");

        var others = allOwners
            .Where(o => o.Key != owner.Key && o.OwnershipMarkers.Count > 0)
            .Where(o => o.OwnershipMarkers.Any(mk => text.Contains(mk, StringComparison.OrdinalIgnoreCase)))
            .Select(o => o.Name)
            .ToList();
        if (others.Count > 0)
            return Result(OwnershipStatus.Changed,
                $"No {owner.Name} markers; the site now carries {string.Join(" and ", others)}'s");

        return Result(OwnershipStatus.Unconfirmed,
            $"No {owner.Name} markers found" + (copyright is not null ? $"; the site says \"© {copyright}\"" : ""));
    }

    /// <summary>The source's own markers if it has any (independents), otherwise its owner's.</summary>
    public static IReadOnlyList<string> MarkersFor(SourceDefinition source, OwnerGroup owner) =>
        source.OwnershipMarkers is { Count: > 0 } own ? own : owner.OwnershipMarkers;

    /// <summary>The first copyright statement in the page's visible text that names someone.</summary>
    public static string? Copyright(string html)
    {
        var text = Space().Replace(WebUtility.HtmlDecode(Tag().Replace(ScriptOrStyle().Replace(html, " "), " ")), " ");
        foreach (Match m in CopyrightLine().Matches(text))
        {
            var holder = m.Groups[1].Value.Trim(' ', ',', '.', '-');
            if (holder.Any(char.IsLetter) && !holder.StartsWith("Infringement", StringComparison.OrdinalIgnoreCase)
                && !holder.StartsWith("All times", StringComparison.OrdinalIgnoreCase))
                return holder;
        }
        return null;
    }

    private static string Host(Uri u) => u.Host.ToLowerInvariant().Replace("www.", "");
    private static bool SameSite(string a, string b) =>
        string.Equals(a.ToLowerInvariant().Replace("www.", ""), b.ToLowerInvariant().Replace("www.", ""), StringComparison.Ordinal);
}

/// <summary>Fetches each source's home page and analyses it. One request per site, a few sites at a time.</summary>
public sealed class OwnershipChecker(HttpClient http, IOptions<SourceCatalog> catalog, IOptions<OwnershipCheckOptions> options, TimeProvider clock)
{
    /// <summary>The page checked for a source: its SiteUrl, or the home page of its feed's site.</summary>
    public static Uri SiteFor(SourceDefinition source) =>
        Uri.TryCreate(source.SiteUrl, UriKind.Absolute, out var site) ? site : new Uri(new Uri(source.FeedUrl), "/");

    public async Task<IReadOnlyList<OwnershipResult>> CheckAllAsync(CancellationToken ct)
    {
        var cat = catalog.Value;
        using var gate = new SemaphoreSlim(Math.Max(1, options.Value.MaxConcurrentChecks));
        var results = new ConcurrentBag<OwnershipResult>();
        // Sources marked CheckOwnership: false (e.g. 9News, whose terms forbid automated access) are never visited.
        await Task.WhenAll(cat.Sources.Where(s => s.CheckOwnership).Select(async source =>
        {
            await gate.WaitAsync(ct);
            try { results.Add(await CheckAsync(source, ct)); }
            finally { gate.Release(); }
        }));
        return results.OrderBy(r => r.SourceId).ToList();
    }

    public async Task<OwnershipResult> CheckAsync(SourceDefinition source, CancellationToken ct)
    {
        var cat = catalog.Value;
        var owner = cat.FindOwner(source.Owner)!;
        var site = SiteFor(source);
        var now = clock.GetUtcNow().UtcDateTime;
        try
        {
            using var response = await http.GetAsync(site, ct);
            if (!response.IsSuccessStatusCode)
                return new(source.Id, OwnershipStatus.Unreachable, $"HTTP {(int)response.StatusCode} from {site.Host}", now);
            var html = await response.Content.ReadAsStringAsync(ct);
            var final = response.RequestMessage?.RequestUri ?? site;
            return OwnershipAnalyser.Analyse(source, owner, cat.Owners, site, final, html, now);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return new(source.Id, OwnershipStatus.Unreachable, $"Couldn't load {site.Host}: {ex.Message}", now);
        }
    }
}

/// <summary>
/// The latest result per source, kept as a small JSON file next to the database (so it survives restarts
/// and lives in the Docker volume). No schema change is needed.
/// </summary>
public sealed class OwnershipStore(string path)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };
    private readonly Lock _lock = new();
    private Snapshot? _cache;

    public sealed record Snapshot(DateTime? LastRunUtc, IReadOnlyDictionary<string, OwnershipResult> Results);

    public Snapshot Load()
    {
        lock (_lock)
        {
            if (_cache is not null) return _cache;
            try
            {
                if (File.Exists(path) && JsonSerializer.Deserialize<StoredFile>(File.ReadAllText(path), Json) is { } f)
                    return _cache = new(f.LastRunUtc, f.Results.ToDictionary(r => r.SourceId));
            }
            catch (JsonException) { /* unreadable file: start again */ }
            return _cache = new(null, new Dictionary<string, OwnershipResult>());
        }
    }

    /// <summary>Saves a run, keeping when each source's status last changed. Returns the sources whose status changed.</summary>
    public IReadOnlyList<(OwnershipResult Now, OwnershipResult? Before)> Save(IReadOnlyList<OwnershipResult> results, DateTime runUtc)
    {
        lock (_lock)
        {
            var before = Load().Results;
            var changes = new List<(OwnershipResult, OwnershipResult?)>();
            var merged = results.Select(r =>
            {
                var previous = before.GetValueOrDefault(r.SourceId);
                var changed = previous is null || previous.Status != r.Status;
                if (changed) changes.Add((r, previous));
                return r with { StatusSinceUtc = changed ? r.CheckedUtc : previous!.StatusSinceUtc ?? previous.CheckedUtc };
            }).ToList();

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new StoredFile(runUtc, merged), Json));
            File.Move(temp, path, overwrite: true);
            _cache = new(runUtc, merged.ToDictionary(r => r.SourceId));
            return changes;
        }
    }

    private sealed record StoredFile(DateTime? LastRunUtc, List<OwnershipResult> Results);
}

/// <summary>
/// Runs the ownership check once a day at <see cref="OwnershipCheckOptions.RunAt"/> (Australian time by
/// default), and soon after startup if the last run is more than a day old. Anything needing review is
/// logged as a warning and shown on the Sources page.
/// </summary>
public sealed class OwnershipCheckService(
    IServiceScopeFactory scopes,
    OwnershipStore store,
    IOptions<OwnershipCheckOptions> options,
    TimeProvider clock,
    ILogger<OwnershipCheckService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.Enabled)
        {
            log.LogInformation("Ownership check is disabled in configuration.");
            return;
        }
        var zone = ResolveZone(o.TimeZone);
        var runAt = TimeOnly.TryParse(o.RunAt, out var t) ? t : new TimeOnly(4, 0);

        var lastRun = store.Load().LastRunUtc;
        if (o.RunOnStartupIfStale && (lastRun is null || clock.GetUtcNow().UtcDateTime - lastRun > TimeSpan.FromHours(24)))
        {
            await Task.Delay(TimeSpan.FromMinutes(Math.Max(0, o.StartupDelayMinutes)), clock, stoppingToken);
            await RunOnceAsync(stoppingToken);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var now = clock.GetUtcNow();
            var next = NextRun(now, runAt, zone);
            log.LogInformation("Next ownership check at {Next:yyyy-MM-dd HH:mm} ({Zone})", TimeZoneInfo.ConvertTime(next, zone), zone.Id);
            await Task.Delay(next - now, clock, stoppingToken);
            await RunOnceAsync(stoppingToken);
        }
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var checker = scope.ServiceProvider.GetRequiredService<OwnershipChecker>();
            var results = await checker.CheckAllAsync(ct);
            var changes = store.Save(results, clock.GetUtcNow().UtcDateTime);

            foreach (var r in results.Where(r => r.NeedsReview))
                log.LogWarning("Ownership check: {Source} needs review ({Status}): {Detail}", r.SourceId, r.Status, r.Detail);
            foreach (var (now, before) in changes.Where(c => c.Before is not null))
                log.LogWarning("Ownership check: {Source} changed from {Before} to {Now}", now.SourceId, before!.Status, now.Status);
            log.LogInformation("Ownership check complete: {Total} sources, {Confirmed} confirmed, {Review} need review, {Unreachable} unreachable",
                results.Count, results.Count(r => r.Status == OwnershipStatus.Confirmed),
                results.Count(r => r.NeedsReview), results.Count(r => r.Status == OwnershipStatus.Unreachable));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            log.LogError(ex, "Ownership check failed");
        }
    }

    /// <summary>The next time-of-day <paramref name="runAt"/> in <paramref name="zone"/> after <paramref name="now"/>.</summary>
    public static DateTimeOffset NextRun(DateTimeOffset now, TimeOnly runAt, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var candidate = local.Date + runAt.ToTimeSpan();
        if (candidate <= local.DateTime) candidate = candidate.AddDays(1);
        // If the time falls in a daylight-saving gap, move forward an hour.
        while (zone.IsInvalidTime(candidate)) candidate = candidate.AddHours(1);
        return new DateTimeOffset(candidate, zone.GetUtcOffset(candidate));
    }

    public static TimeZoneInfo ResolveZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // Fallback if the system has no time zone data: eastern Australian standard time.
            return TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.FromHours(10), id, id);
        }
    }
}
