using System.Globalization;

namespace AdminTools.Engine.Events;

/// <summary>What the Events page narrows a log down to. Levels, time and sources become Windows' own query (so Windows does
/// the narrowing); the words in the text are matched here, since Windows' query cannot search text.</summary>
public sealed class EventFilter
{
    public IReadOnlyCollection<EventSeverity> Severities { get; init; } = [];
    public DateTimeOffset? From { get; init; }
    public DateTimeOffset? To { get; init; }
    public IReadOnlyCollection<string> Sources { get; init; } = [];
    public string Text { get; init; } = "";

    /// <summary>The query for Windows' event log: "*" (everything) when levels, time and sources do not narrow it.</summary>
    public string ToXPath()
    {
        var conditions = new List<string>();
        if (Severities.Count > 0)
            conditions.Add("(" + string.Join(" or ", Severities.Select(Level)) + ")");
        if (From != null || To != null)
        {
            var time = new List<string>();
            if (From is { } from) time.Add($"@SystemTime>='{Utc(from)}'");
            if (To is { } to) time.Add($"@SystemTime<='{Utc(to)}'");
            conditions.Add("TimeCreated[" + string.Join(" and ", time) + "]");
        }
        if (Sources.Count > 0)
            conditions.Add("Provider[" + string.Join(" or ", Sources.Select(s => $"@Name={Quote(s)}")) + "]");
        return conditions.Count == 0 ? "*" : "*[System[" + string.Join(" and ", conditions) + "]]";
    }

    /// <summary>True when the text is empty or any of the message, the source or the event number holds it (in any case).</summary>
    public bool MatchesText(EventEntry entry) =>
        Text.Length == 0
        || entry.Message.Contains(Text, StringComparison.CurrentCultureIgnoreCase)
        || entry.Source.Contains(Text, StringComparison.CurrentCultureIgnoreCase)
        || entry.Id.ToString(CultureInfo.InvariantCulture).Contains(Text, StringComparison.Ordinal);

    private static string Level(EventSeverity severity) =>
        severity == EventSeverity.Information ? "Level=4 or Level=0" : $"Level={(int)severity}";

    private static string Utc(DateTimeOffset time) =>
        time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    // Windows' query has no way to escape a quote, so a name that holds an apostrophe goes in double quotes.
    private static string Quote(string name) => name.Contains('\'') ? $"\"{name}\"" : $"'{name}'";
}
