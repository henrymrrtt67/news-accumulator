using NewsAccumulator.Web.Models;

namespace NewsAccumulator.Web.Services;

public sealed record FetchResult(SourceDefinition Source, IReadOnlyList<FeedItem> Items, string? Error);

/// <summary>Downloads and parses a single feed. Typed HttpClient, registered in Program.cs.</summary>
public sealed class FeedFetcher(HttpClient http, ILogger<FeedFetcher> log)
{
    public async Task<FetchResult> FetchAsync(SourceDefinition source, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(source.FeedUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
                return new(source, [], $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            var items = FeedParser.Parse(stream);
            return new(source, items, items.Count == 0 ? "Feed contained no items" : null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogWarning("Feed {Source} failed: {Message}", source.Id, ex.Message);
            return new(source, [], ex.GetType().Name + ": " + ex.Message);
        }
    }
}
