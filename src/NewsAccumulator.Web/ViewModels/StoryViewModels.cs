using NewsAccumulator.Web.Models;

namespace NewsAccumulator.Web.ViewModels;

public sealed record ArticleView(
    int Id,
    string Title,
    string Url,
    string Summary,
    DateTime PublishedUtc,
    SourceDefinition Source,
    OwnerGroup Owner);

/// <summary>One real-world story and every article we found about it.</summary>
public sealed record Story(
    int Id,
    ArticleView Lead,
    IReadOnlyList<ArticleView> Articles,
    IReadOnlyList<OwnerGroup> CoveredBy,
    IReadOnlyList<OwnerGroup> NotCoveredBy)
{
    /// <summary>The first article published — "first reported by".</summary>
    public ArticleView First => Articles.MinBy(a => a.PublishedUtc)!;
    public DateTime LatestUtc => Articles.Max(a => a.PublishedUtc);
    public int OutletCount => Articles.Select(a => a.Source.Name).Distinct().Count();
}

public enum StoryView { Top, Latest }

public sealed class StoryListViewModel
{
    public required IReadOnlyList<Story> Stories { get; init; }
    public required StoryView View { get; init; }
    public required IReadOnlyList<OwnerGroup> Owners { get; init; }
    public OwnerGroup? OwnerFilter { get; init; }
    public bool Exclusive { get; init; }
    public int TotalArticles { get; init; }
    public DateTime? BuiltUtc { get; init; }
}

public sealed class SourcesViewModel
{
    public required IReadOnlyList<OwnerSummary> Owners { get; init; }
    public required int TotalArticles { get; init; }
    public required int WindowHours { get; init; }
}

public sealed record OwnerSummary(OwnerGroup Owner, int ArticleCount, int StoryCount, IReadOnlyList<SourceSummary> Sources);

public sealed record SourceSummary(SourceDefinition Source, FeedStatus? Status, int ArticleCount);
