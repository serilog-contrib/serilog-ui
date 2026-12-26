using System.Xml;
using Serilog.Ui.Core.Models;

namespace Serilog.Ui.Web.RazorUi;

/// <summary>
/// Splits the properties of a log event into single ones. The content is untrusted log data.
/// </summary>
internal static class LogPropertiesReader
{
    // more is no list to read, and a page has up to 100 logs
    private const int MaxProperties = 1000;

    // the markup of a property is about that of this many tokens
    private const int TokensPerProperty = 10;

    /// <summary>
    /// Reads a JSON object, or the XML that Serilog writes. Anything else becomes one property with the whole content.
    /// </summary>
    /// <param name="content">The properties as stored.</param>
    /// <param name="kind">How to read the content.</param>
    /// <param name="budget">What is left to format on the page.</param>
    public static IReadOnlyList<LogPropertyModel> Read(string content, CodeKind kind, FormatBudget budget)
    {
        var properties = new Properties(budget);
        try
        {
            if (content.Length <= CodeFormatter.MaxInputLength
                && (kind == CodeKind.Json ? TryReadJson(properties, content) : TryReadXml(properties, content)))
            {
                return properties.Items;
            }
        }
        catch (Exception ex) when (CodeFormatter.IsInvalidContent(ex))
        {
            // shown as a whole below
        }

        properties.Refund();
        var code = CodeFormatter.Format(content, kind, budget);

        return
        [
            new LogPropertyModel(
                nameof(LogModel.Properties), LogPropertyKind.Code, content, code, code.IsJson, IsWholeContent: true)
        ];
    }

    private static bool TryReadJson(Properties properties, string content)
    {
        using var document = JsonDocument.Parse(content);
        if (document.RootElement.ValueKind != JsonValueKind.Object) return false;

        foreach (var property in document.RootElement.EnumerateObject())
        {
            var value = property.Value;
            var added = value.ValueKind switch
            {
                JsonValueKind.Object or JsonValueKind.Array => properties.TryAddCode(property.Name, value.GetRawText(), CodeKind.Json),
                JsonValueKind.String => properties.TryAddText(property.Name, value.GetString()!, false),
                _ => properties.TryAddText(property.Name, value.GetRawText(), true)
            };
            if (!added) return false;
        }

        return true;
    }

    // <properties><property key="Name">value</property></properties>, where a value can be a structure, sequence or dictionary
    private static bool TryReadXml(Properties properties, string content)
    {
        if (CodeFormatter.LoadXml(content).DocumentElement is not { Name: "properties" } root) return false;

        foreach (XmlNode node in root.ChildNodes)
        {
            if (node is XmlWhitespace) continue;
            if (node is not XmlElement { Name: "property" } property || !property.HasAttribute("key")) return false;

            var name = property.GetAttribute("key");
            var values = property.ChildNodes.Cast<XmlNode>().Where(child => child is not XmlWhitespace).ToList();
            var added = values switch
            {
                [XmlElement value] => properties.TryAddCode(name, value.OuterXml, CodeKind.Xml),
                _ when values.Exists(value => value is XmlElement) => properties.TryAddCode(name, property.OuterXml, CodeKind.Xml),
                _ => properties.TryAddText(name, property.InnerText, false)
            };
            if (!added) return false;
        }

        return true;
    }

    // collects the properties until there is too much to show
    private sealed class Properties(FormatBudget budget)
    {
        private readonly int _characters = budget.Characters;
        private readonly int _tokens = budget.Tokens;

        public List<LogPropertyModel> Items { get; } = [];

        public bool TryAddText(string name, string text, bool isJson) =>
            TryAdd(new LogPropertyModel(name, LogPropertyKind.Text, text, null, isJson));

        public bool TryAddCode(string name, string text, CodeKind kind)
        {
            var code = CodeFormatter.Format(text, kind, budget);

            return TryAdd(new LogPropertyModel(name, LogPropertyKind.Code, text, code, code.IsJson));
        }

        /// <summary>
        /// Gives back what the properties have taken from the budget: they are not shown.
        /// </summary>
        public void Refund() => budget.Refund(_characters - budget.Characters, _tokens - budget.Tokens);

        // the limits of one document apply to all its properties together
        private bool TryAdd(LogPropertyModel property)
        {
            Items.Add(property);

            return Items.Count <= MaxProperties
                   && budget.TrySpend(0, TokensPerProperty)
                   && _characters - budget.Characters <= CodeFormatter.MaxOutputLength
                   && _tokens - budget.Tokens <= CodeFormatter.MaxTokens;
        }
    }
}
