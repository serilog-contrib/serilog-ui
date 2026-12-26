using System.Text.RegularExpressions;

namespace Serilog.Ui.Web.RazorUi;

/// <summary>
/// Finds the exception types and methods in the text of a .NET exception. The text is untrusted log data and is not changed.
/// </summary>
internal static partial class StackTraceFormatter
{
    /// <summary>
    /// Splits the text of an exception into typed tokens.
    /// </summary>
    /// <param name="text">The text, not HTML encoded.</param>
    /// <param name="budget">What is left to format on the page. Without enough of it, the text stays in one part.</param>
    public static CodeContent Format(string text, FormatBudget budget)
    {
        List<CodeToken> tokens = [];
        var end = 0;

        if (text.Length <= Math.Min(CodeFormatter.MaxInputLength, budget.Characters))
        {
            foreach (Match match in Parts().Matches(text))
            {
                // too many already: the rest need not be read
                if (tokens.Count > budget.Tokens) break;

                var part = match.Groups["type"] is { Success: true } type ? type : match.Groups["method"];
                Add(text[end..part.Index], CodeTokenType.Text);
                Add(part.Value, part.Name == "type" ? CodeTokenType.Exception : CodeTokenType.Method);
                end = part.Index + part.Length;
            }
        }

        Add(text[end..], CodeTokenType.Text);
        if (!budget.TrySpend(text.Length, tokens.Count)) tokens = [new CodeToken(text, CodeTokenType.Text)];

        return new CodeContent(CodeKind.Plain, tokens);

        void Add(string value, CodeTokenType type)
        {
            if (value.Length > 0) tokens.Add(new CodeToken(value, type));
        }
    }

    // "Some.Type: message" at the start and after "--->", and "   at Some.Name.Class.Method(" with its class and method.
    // Without backtracking, the time grows with the length of the text only.
    [GeneratedRegex(
        @"(?:\A|^[ \t]*--->[ ](?:\(Inner Exception #\d+\)[ ])?)(?<type>[\w.`+]+):|^[ \t]+at[ ](?:[^\s.(]+\.)*(?<method>[^\s.(]+\.\.?[^\s.(]+)\(",
        RegexOptions.Multiline | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Parts();
}
