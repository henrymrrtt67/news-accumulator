namespace NewsAccumulator.Web.Models;

/// <summary>
/// A single article seen in a feed. We only keep the headline, a short
/// snippet and the link back to the publisher — never the full text.
/// </summary>
public class Article
{
    public int Id { get; set; }
    public string SourceId { get; set; } = "";
    public string Title { get; set; } = "";

    /// <summary>Canonical URL (tracking parameters removed). Unique.</summary>
    public string Url { get; set; } = "";

    /// <summary>Plain-text snippet, truncated. May be empty.</summary>
    public string Summary { get; set; } = "";

    /// <summary>The publisher's section/topic tags, joined with '|'. Used to categorise the article.</summary>
    public string FeedTags { get; set; } = "";

    /// <summary>When the publisher says it was published (UTC). Falls back to first-seen.</summary>
    public DateTime PublishedUtc { get; set; }
    public DateTime FirstSeenUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
}

/// <summary>Result of the most recent poll of each feed, shown on the Sources page.</summary>
public class FeedStatus
{
    public string SourceId { get; set; } = "";
    public DateTime? LastAttemptUtc { get; set; }
    public DateTime? LastSuccessUtc { get; set; }
    public int LastItemCount { get; set; }
    public string? LastError { get; set; }
}
