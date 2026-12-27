using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Xml;

namespace Serilog.Ui.Web.RazorUi;

/// <summary>
/// How a text is to be read.
/// </summary>
[Experimental("SERILOGUI001")]
public enum CodeKind
{
    /// <summary>Shown as it is.</summary>
    Plain,

    /// <summary>A JSON document.</summary>
    Json,

    /// <summary>An XML document.</summary>
    Xml
}

/// <summary>
/// What a part of a formatted text is.
/// </summary>
[Experimental("SERILOGUI001")]
public enum CodeTokenType
{
    /// <summary>Anything without a type of its own.</summary>
    Text,

    /// <summary>Brackets, separators and the like.</summary>
    Punctuation,

    /// <summary>A JSON property name, or an XML element or attribute name.</summary>
    Name,

    /// <summary>A JSON string, or an XML attribute value.</summary>
    String,

    /// <summary>A JSON number.</summary>
    Number,

    /// <summary>A JSON true, false or null.</summary>
    Keyword,

    /// <summary>The type of an exception.</summary>
    Exception,

    /// <summary>A method in a stack trace, with its class.</summary>
    Method
}

/// <summary>
/// A part of a formatted text.
/// </summary>
/// <param name="Text">The text, not HTML encoded.</param>
/// <param name="Type">What the text is.</param>
[Experimental("SERILOGUI001")]
public sealed record CodeToken(string Text, CodeTokenType Type);

/// <summary>
/// A formatted text.
/// </summary>
/// <param name="Kind">How the text was read; <see cref="CodeKind.Plain"/> when it was left as it is.</param>
/// <param name="Tokens">The parts of the text; joined, they are the whole text.</param>
/// <param name="IsJson">Whether the text is a JSON document, formatted or not.</param>
[Experimental("SERILOGUI001")]
public sealed record CodeContent(CodeKind Kind, IReadOnlyList<CodeToken> Tokens, bool IsJson = false);

/// <summary>
/// Indents JSON and XML and splits it into typed tokens. The content is untrusted log data.
/// </summary>
internal static class CodeFormatter
{
    // the default of JsonDocument, applied to XML as well: it bounds the recursion and the indentation
    private const int MaxDepth = 64;

    // log content has no size limit of its own, and indentation can multiply it many times over
    internal const int MaxInputLength = 200_000;
    internal const int MaxOutputLength = 1_000_000;

    // each one is an element in the page; this is JSON of about 9,000 lines
    internal const int MaxTokens = 50_000;

    /// <summary>
    /// Formats a text. Content that cannot be shown faithfully as the requested kind, or that is too large to format,
    /// is returned unchanged, as plain text.
    /// </summary>
    /// <param name="content">The text to format.</param>
    /// <param name="kind">How to read the text.</param>
    /// <param name="budget">What is left to format on the page; that of a whole page when it is not given.</param>
    public static CodeContent Format(string content, CodeKind kind, FormatBudget? budget = null)
    {
        budget ??= new FormatBudget();
        var tokens = new Output(Math.Min(MaxOutputLength, budget.Characters), Math.Min(MaxTokens, budget.Tokens));
        var isJson = false;
        try
        {
            switch (content.Length > MaxInputLength ? CodeKind.Plain : kind)
            {
                case CodeKind.Json:
                    using (var document = JsonDocument.Parse(content))
                    {
                        isJson = true;
                        WriteJson(tokens, document.RootElement, 0);
                    }

                    return Formatted();
                case CodeKind.Xml when TryWriteXml(tokens, content):
                    return Formatted();
            }
        }
        catch (OutputTooLargeException)
        {
            // shown as plain text below
        }
        catch (Exception ex) when (IsInvalidContent(ex))
        {
            isJson = false;
        }

        return new CodeContent(CodeKind.Plain, [new CodeToken(content, CodeTokenType.Text)], isJson);

        CodeContent Formatted()
        {
            budget.TrySpend(tokens.Length, tokens.Tokens.Count);

            return new CodeContent(kind, tokens.Tokens, isJson);
        }
    }

    /// <summary>
    /// Whether an exception means that a text is no valid JSON or XML document.
    /// </summary>
    // ArgumentException and InvalidOperationException: text or escapes that are not valid UTF-16
    public static bool IsInvalidContent(Exception exception) =>
        exception is JsonException or XmlException or ArgumentException or InvalidOperationException;

    /// <summary>
    /// Reads an XML document without following anything outside it.
    /// </summary>
    public static XmlDocument LoadXml(string content)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        var document = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(content), settings);
        document.Load(reader);

        return document;
    }

    /// <summary>
    /// Writes a JSON value on one line, with the characters of its strings as they are.
    /// </summary>
    public static string Compact(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(',', element.EnumerateObject()
            .Select(property => $"{Quote(property.Name)}:{Compact(property.Value)}")) + "}",
        JsonValueKind.Array => "[" + string.Join(',', element.EnumerateArray().Select(Compact)) + "]",
        JsonValueKind.String => Quote(element.GetString()!),
        _ => element.GetRawText()
    };

    private static void WriteJson(Output tokens, JsonElement element, int depth)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                Punctuation(tokens, "{");
                var properties = 0;
                foreach (var property in element.EnumerateObject())
                {
                    if (properties++ > 0) Punctuation(tokens, ",");
                    NewLine(tokens, depth + 1);
                    tokens.Add(new CodeToken(Quote(property.Name), CodeTokenType.Name));
                    Punctuation(tokens, ":");
                    tokens.Add(new CodeToken(" ", CodeTokenType.Text));
                    WriteJson(tokens, property.Value, depth + 1);
                }

                if (properties > 0) NewLine(tokens, depth);
                Punctuation(tokens, "}");
                break;
            case JsonValueKind.Array:
                Punctuation(tokens, "[");
                var items = 0;
                foreach (var item in element.EnumerateArray())
                {
                    if (items++ > 0) Punctuation(tokens, ",");
                    NewLine(tokens, depth + 1);
                    WriteJson(tokens, item, depth + 1);
                }

                if (items > 0) NewLine(tokens, depth);
                Punctuation(tokens, "]");
                break;
            case JsonValueKind.String:
                tokens.Add(new CodeToken(Quote(element.GetString()!), CodeTokenType.String));
                break;
            case JsonValueKind.Number:
                tokens.Add(new CodeToken(element.GetRawText(), CodeTokenType.Number));
                break;
            default:
                tokens.Add(new CodeToken(element.GetRawText(), CodeTokenType.Keyword));
                break;
        }
    }

    // Escapes only what JSON requires (and the two line separators): the System.Text.Json encoders,
    // the relaxed one included, turn emoji and some spaces into \u escapes. Razor does the HTML encoding.
    private static string Quote(string value)
    {
        var quoted = new StringBuilder("\"", value.Length + 2);
        foreach (var c in value)
        {
            _ = c switch
            {
                '"' => quoted.Append("\\\""),
                '\\' => quoted.Append(@"\\"),
                '\n' => quoted.Append(@"\n"),
                '\r' => quoted.Append(@"\r"),
                '\t' => quoted.Append(@"\t"),
                _ when char.IsControl(c) || c is '\u2028' or '\u2029' => quoted.Append($"\\u{(int)c:x4}"),
                _ => quoted.Append(c)
            };
        }

        return quoted.Append('"').ToString();
    }

    private static bool TryWriteXml(Output tokens, string content)
    {
        var first = true;
        foreach (XmlNode node in LoadXml(content).ChildNodes)
        {
            if (node is XmlWhitespace) continue;
            if (!first) NewLine(tokens, 0);
            first = false;
            if (!TryWriteNode(tokens, node, 0, true)) return false;
        }

        return true;
    }

    private static bool TryWriteNode(Output tokens, XmlNode node, int depth, bool indent)
    {
        switch (node)
        {
            case XmlElement element:
                return TryWriteElement(tokens, element, depth, indent);
            case XmlCDataSection:
                Punctuation(tokens, "<![CDATA[");
                tokens.Add(new CodeToken(node.Value!, CodeTokenType.Text));
                Punctuation(tokens, "]]>");
                break;
            case XmlCharacterData and not XmlComment:
                tokens.Add(new CodeToken(Escape(node.Value!), CodeTokenType.Text));
                break;
            default:
                // comments, processing instructions and the declaration
                tokens.Add(new CodeToken(node.OuterXml, CodeTokenType.Text));
                break;
        }

        return true;
    }

    private static bool TryWriteElement(Output tokens, XmlElement element, int depth, bool indent)
    {
        if (depth >= MaxDepth) return false;

        Punctuation(tokens, "<");
        tokens.Add(new CodeToken(element.Name, CodeTokenType.Name));
        foreach (XmlAttribute attribute in element.Attributes)
        {
            tokens.Add(new CodeToken(" ", CodeTokenType.Text));
            tokens.Add(new CodeToken(attribute.Name, CodeTokenType.Name));
            Punctuation(tokens, "=");
            // a parser turns a literal line break or tab in an attribute into a space
            var value = Escape(attribute.Value).Replace("\"", "&quot;").Replace("\n", "&#xA;").Replace("\t", "&#x9;");
            tokens.Add(new CodeToken($"\"{value}\"", CodeTokenType.String));
        }

        if (element.IsEmpty)
        {
            Punctuation(tokens, " />");
            return true;
        }

        Punctuation(tokens, ">");

        // indenting adds whitespace, so it is only done where the whitespace carries no meaning
        var children = element.ChildNodes.Cast<XmlNode>().ToList();
        indent = indent
                 && element.GetAttribute("xml:space") != "preserve"
                 && children.Any(c => c is not XmlWhitespace)
                 && children.All(c => c is XmlElement or XmlComment or XmlProcessingInstruction
                                      // a space on one line, as in <b>a</b> <i>b</i>, separates words
                                      || (c is XmlWhitespace && c.Value!.Contains('\n')));

        foreach (var child in children)
        {
            if (indent)
            {
                if (child is XmlWhitespace) continue;
                NewLine(tokens, depth + 1);
            }

            if (!TryWriteNode(tokens, child, depth + 1, indent)) return false;
        }

        if (indent) NewLine(tokens, depth);
        Punctuation(tokens, "</");
        tokens.Add(new CodeToken(element.Name, CodeTokenType.Name));
        Punctuation(tokens, ">");

        return true;
    }

    // a literal carriage return would be read back as a line feed
    private static string Escape(string value) =>
        value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\r", "&#xD;");

    private static void Punctuation(Output tokens, string text) =>
        tokens.Add(new CodeToken(text, CodeTokenType.Punctuation));

    private static void NewLine(Output tokens, int depth) =>
        tokens.Add(new CodeToken("\n" + new string(' ', depth * 4), CodeTokenType.Text));

    // collects the tokens and stops the writing as soon as they are too long or too many
    private sealed class Output(int maxLength, int maxTokens)
    {
        public int Length { get; private set; }

        public List<CodeToken> Tokens { get; } = [];

        public void Add(CodeToken token)
        {
            Length += token.Text.Length;
            if (Length > maxLength || Tokens.Count == maxTokens) throw new OutputTooLargeException();

            Tokens.Add(token);
        }
    }

    private sealed class OutputTooLargeException : Exception;
}
