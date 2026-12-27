namespace Serilog.Ui.Web.RazorUi;

/// <summary>
/// Reads what an exception is about from the JSON that some sinks store it as. The content is untrusted log data.
/// </summary>
internal static class JsonExceptionReader
{
    /// <summary>
    /// Reads the class and message of an exception, as "Class: message".
    /// </summary>
    /// <param name="content">The exception as stored.</param>
    /// <returns>Null when the content is no JSON object with a class and a message.</returns>
    public static string? ReadSummary(string content)
    {
        if (content.Length > CodeFormatter.MaxInputLength || content.AsSpan().TrimStart() is not ['{' or '[', ..]) return null;

        try
        {
            using var document = JsonDocument.Parse(content);
            var exception = document.RootElement;
            // the Elasticsearch sink writes a list that starts with the outermost exception
            if (exception.ValueKind == JsonValueKind.Array) exception = exception.EnumerateArray().FirstOrDefault();
            // our MongoDB provider wraps the document of the sink
            if (Property(exception, "_v") is { ValueKind: JsonValueKind.Object } wrapped) exception = wrapped;

            var type = Text(Property(exception, "ClassName")) ?? TypeName(Property(exception, "_t"));
            var message = Text(Property(exception, "Message"));

            return type is null || message is null ? null : $"{type}: {message}";
        }
        catch (Exception ex) when (CodeFormatter.IsInvalidContent(ex))
        {
            return null;
        }
    }

    private static JsonElement? Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : null;

    private static string? Text(JsonElement? element) =>
        element is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;

    // MongoDB writes the name of the class, or the names from the base class to the class
    private static string? TypeName(JsonElement? element) =>
        Text(element is { ValueKind: JsonValueKind.Array } names ? names.EnumerateArray().LastOrDefault() : element);
}
