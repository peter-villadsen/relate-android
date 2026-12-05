using System.Text.RegularExpressions;

namespace PocketGraph.Services;

/// <summary>What a captured line of text refers to: <c>#topics</c> and <c>@people</c>.</summary>
public sealed record ParsedCapture(IReadOnlyList<string> Topics, IReadOnlyList<string> People);

/// <summary>
/// Extracts <c>#topic</c> and <c>@Person</c> mentions. Underscores join words, so
/// <c>@Anna_Larsen</c> is the person "Anna Larsen" and <c>#graph_db</c> the topic "graph db".
/// Topics are lower-cased; people keep their capitalisation.
/// </summary>
public static partial class CaptureParser
{
    [GeneratedRegex(@"(?<![\w#])#([\p{L}\p{N}_-]+)")]
    private static partial Regex TopicRegex();

    [GeneratedRegex(@"(?<![\w@])@([\p{L}\p{N}_.-]*[\p{L}\p{N}])")]
    private static partial Regex PersonRegex();

    public static ParsedCapture Parse(string text)
    {
        var topics = TopicRegex().Matches(text)
            .Select(m => m.Groups[1].Value.Replace('_', ' ').Trim().ToLowerInvariant())
            .Where(t => t.Length > 0)
            .Distinct()
            .ToList();

        var people = PersonRegex().Matches(text)
            .Select(m => m.Groups[1].Value.Replace('_', ' ').Trim())
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ParsedCapture(topics, people);
    }
}
