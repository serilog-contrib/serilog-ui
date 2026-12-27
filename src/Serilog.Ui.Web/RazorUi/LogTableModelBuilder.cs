using System.Globalization;
using System.Reflection;
using System.Text.Json.Serialization;
using Serilog.Ui.Core.Models;
using Serilog.Ui.Web.Endpoints;
using Serilog.Ui.Web.Models;

namespace Serilog.Ui.Web.RazorUi;

/// <summary>
/// Turns the logs of a provider into the view model of the log table.
/// </summary>
internal static class LogTableModelBuilder
{
    private const int ExceptionLineLength = 500;

    private static readonly JsonSerializerOptions ApiJson = JsonSerializerOptionsFactory.GetDefaultOptions;

    public static LogTableModel Build(IEnumerable<LogModel> logs, int total, LogPageQuery query, UiOptions options)
    {
        options.ColumnsInfo.TryGetValue(query.Table, out var columns);
        var showException = !IsRemoved(columns, nameof(LogModel.Exception));
        var budget = new FormatBudget();
        var exceptionAsString = options.RenderExceptionAsStringKeys.Contains(query.Table);

        var rows = logs.Select(log =>
            {
                var exception = showException && !string.IsNullOrEmpty(log.Exception)
                    ? CodeFormatter.Format(log.Exception, exceptionAsString ? CodeKind.Plain : KindOf(log.PropertyType), budget)
                    : null;
                if (exception?.Kind == CodeKind.Plain) exception = StackTraceFormatter.Format(log.Exception!, budget);
                var summary = exception is null ? null : ExceptionSummary(log.Exception!);

                return new LogRowModel(
                    log.RowNo,
                    log.Level ?? string.Empty,
                    RoundTrip(log.Timestamp),
                    log.Message ?? string.Empty,
                    exception,
                    summary,
                    summary ?? (exception is null ? null : ExceptionLine(log.Exception!, exception.Kind)),
                    Columns(log, columns, budget),
                    IsRemoved(columns, nameof(LogModel.Properties)) || string.IsNullOrEmpty(log.Properties)
                        ? []
                        : LogPropertiesReader.Read(log.Properties, KindOf(log.PropertyType), budget));
            })
            .ToList();

        var totalPages = (int)Math.Max(1, ((long)total + query.EntriesPerPage - 1) / query.EntriesPerPage);

        return new LogTableModel(
            query,
            rows,
            total,
            totalPages,
            options.DisabledSortOnKeys.Contains(query.Table),
            options.ExpandDropdownsByDefault);
    }

    private static bool IsRemoved(ColumnsInfo? columns, string name) => columns?.RemovedColumns.Contains(name) == true;

    // the first line of a text; a JSON or XML document says nothing in its first line, so its lines are joined
    private static string? ExceptionLine(string exception, CodeKind kind)
    {
        var lines = Lines(exception);
        // one that is too large to format is plain as well
        var isDocument = kind != CodeKind.Plain || lines is [['{' or '<', ..], ..];

        return Cut(isDocument ? string.Join(' ', lines) : lines.FirstOrDefault());
    }

    private static string? ExceptionSummary(string exception) =>
        JsonExceptionReader.ReadSummary(exception) is { } summary ? Cut(string.Join(' ', Lines(summary))) : null;

    private static string[] Lines(string text) =>
        text.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static string? Cut(string? line) => line?.Length > ExceptionLineLength ? line[..ExceptionLineLength] : line;

    private static CodeKind KindOf(string? propertyType) =>
        string.Equals(propertyType, "json", StringComparison.OrdinalIgnoreCase) ? CodeKind.Json : CodeKind.Xml;

    private static List<LogPropertyModel> Columns(LogModel log, ColumnsInfo? columns, FormatBudget budget) =>
        (columns?.AdditionalColumns ?? [])
        .Select(column => AdditionalProperty(log, column, budget))
        .OfType<LogPropertyModel>()
        .OrderBy(property => property.Kind == LogPropertyKind.Code)
        .ToList();

    private static LogPropertyModel? AdditionalProperty(LogModel log, AdditionalColumn column, FormatBudget budget)
    {
        // the first match is the most derived one, when a property hides another
        var property = log.GetType()
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(p => p.Name == column.Name);

        // what the JSON API leaves out is not shown either
        if (property?.GetMethod is not { IsPublic: true }
            || property.GetIndexParameters().Length > 0
            || property.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always })
        {
            return null;
        }

        object? value;
        try
        {
            value = property.GetValue(log);
        }
        // the getter is code of the app: one bad row must not break the page
        catch (TargetInvocationException)
        {
            return new LogPropertyModel(column.Name, LogPropertyKind.Text, "(could not be read)", null);
        }

        if (value is null) return null;

        var (text, isJson) = AsApiText(value);

        return value switch
        {
            _ when column.CodeType is CodeType.Json => CodeProperty(column.Name, text, CodeKind.Json, budget),
            _ when column.CodeType is CodeType.Xml => CodeProperty(column.Name, text, CodeKind.Xml, budget),
            bool => new LogPropertyModel(column.Name, LogPropertyKind.Boolean, text, null, true),
            DateTime date => new LogPropertyModel(column.Name, LogPropertyKind.DateTime, RoundTrip(date), null),
            DateTimeOffset date => new LogPropertyModel(column.Name, LogPropertyKind.DateTime,
                date.ToString("O", CultureInfo.InvariantCulture), null),
            _ => new LogPropertyModel(column.Name, LogPropertyKind.Text, text, null, isJson)
        };
    }

    private static LogPropertyModel CodeProperty(string name, string text, CodeKind kind, FormatBudget budget)
    {
        var code = CodeFormatter.Format(text, kind, budget);

        return new LogPropertyModel(name, LogPropertyKind.Code, text, code, code.IsJson);
    }

    private static string RoundTrip(DateTime date) => date.ToString("O", CultureInfo.InvariantCulture);

    // a value as the JSON API sends it: the content of a JSON string, the JSON of anything else
    private static (string Text, bool IsJson) AsApiText(object value)
    {
        if (value is string text) return (text, false);

        try
        {
            var json = JsonSerializer.SerializeToElement(value, value.GetType(), ApiJson);

            return json.ValueKind == JsonValueKind.String
                ? (json.GetString()!, false)
                : (CodeFormatter.Compact(json), true);
        }
        // one odd value (a cycle, NaN, a throwing getter) must not break the page
        catch (Exception)
        {
            return (Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty, false);
        }
    }
}
