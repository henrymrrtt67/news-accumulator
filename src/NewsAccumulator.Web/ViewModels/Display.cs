namespace NewsAccumulator.Web.ViewModels;

/// <summary>Formatting helpers for Razor views. Times are shown in Sydney time.</summary>
public static class Display
{
    private static readonly TimeZoneInfo Sydney = FindSydney();

    private static TimeZoneInfo FindSydney()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.Utc; }
    }

    public static string Local(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Sydney)
            .ToString("ddd d MMM, h:mm tt");

    public static string Ago(DateTime utc)
    {
        var span = DateTime.UtcNow - utc;
        if (span < TimeSpan.FromMinutes(1)) return "just now";
        if (span < TimeSpan.FromHours(1)) return $"{(int)span.TotalMinutes}m ago";
        if (span < TimeSpan.FromDays(1)) return $"{(int)span.TotalHours}h ago";
        return $"{(int)span.TotalDays}d ago";
    }

    public static string Iso(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("O");

    public static string Plural(int n, string word) =>
        n == 1 ? $"1 {word}"
        : word.EndsWith('y') && !"aeiou".Contains(word[^2]) ? $"{n} {word[..^1]}ies"
        : $"{n} {word}s";
}
