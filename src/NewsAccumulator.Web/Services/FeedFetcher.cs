using NewsAccumulator.Web.Models;

namespace NewsAccumulator.Web.Services;

public sealed record FetchResult(SourceDefinition Source, IReadOnlyList<FeedItem> Items, string? Error);

/// <summary>Downloads and parses an outlet's feeds. Typed HttpClient, registered in Program.cs.</summary>
public sealed class FeedFetcher(HttpClient http, ILogger<FeedFetcher> log)
{
    /// <summary>
    /// Reads every feed of the outlet (usually one; merged outlets like SBS have several) and combines the items.
    /// If some feeds fail but others work, the items are kept and the error notes which feed failed.
    /// </summary>
    public async Task<FetchResult> FetchAsync(SourceDefinition source, CancellationToken ct)
    {
        var urls = source.AllFeedUrls.ToList();
        var items = new List<FeedItem>();
        var errors = new List<string>();
        foreach (var url in urls)
        {
            var (feedItems, error) = await FetchOneAsync(source, url, ct);
            items.AddRange(feedItems);
            if (error is not null) errors.Add(urls.Count == 1 ? error : $"{url}: {error}");
        }
        return new(source, items, errors.Count == 0 ? null : string.Join("; ", errors));
    }

    private async Task<(IReadOnlyList<FeedItem> Items, string? Error)> FetchOneAsync(SourceDefinition source, string url, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
                return ([], $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            var items = FeedParser.Parse(stream, response.RequestMessage?.RequestUri ?? new Uri(url));
            return (items, items.Count == 0 ? "Feed contained no items" : null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogWarning("Feed {Source} ({Url}) failed: {Message}", source.Id, url, ex.Message);
            return ([], ex.GetType().Name + ": " + ex.Message);
        }
    }
}
