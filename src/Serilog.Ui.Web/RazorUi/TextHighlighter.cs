namespace Serilog.Ui.Web.RazorUi;

/// <summary>
/// Finds the search text in a text that is shown.
/// </summary>
internal static class TextHighlighter
{
    // Every match is an element in the page. The list shows three lines of a text, which are all in this part.
    private const int MaxLength = 2_000;
    private const int MaxMatches = 100;

    /// <summary>
    /// Splits a text into the parts that match the search and the parts between them. Joined, they are the whole text.
    /// Only the first matches at the start of the text are found.
    /// </summary>
    /// <param name="text">The text, not HTML encoded.</param>
    /// <param name="search">What to look for: literally, in upper or lower case.</param>
    public static IReadOnlyList<(string Text, bool Match)> Split(string text, string? search)
    {
        if (string.IsNullOrEmpty(search)) return [(text, false)];

        List<(string, bool)> parts = [];
        var start = 0;
        var end = Math.Min(text.Length, MaxLength);

        for (var count = 0; count < MaxMatches; count++)
        {
            var match = text.IndexOf(search, start, end - start, StringComparison.OrdinalIgnoreCase);
            if (match < 0) break;

            if (match > start) parts.Add((text[start..match], false));
            parts.Add((text.Substring(match, search.Length), true));
            start = match + search.Length;
        }

        if (start < text.Length || parts.Count == 0) parts.Add((text[start..], false));

        return parts;
    }
}
