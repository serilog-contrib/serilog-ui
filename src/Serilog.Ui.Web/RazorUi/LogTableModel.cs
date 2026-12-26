using System.Diagnostics.CodeAnalysis;

namespace Serilog.Ui.Web.RazorUi;

/// <summary>
/// How a log property is to be shown.
/// </summary>
[Experimental("SERILOGUI001")]
public enum LogPropertyKind
{
    /// <summary>A text.</summary>
    Text,

    /// <summary>A true or false.</summary>
    Boolean,

    /// <summary>A date and time.</summary>
    DateTime,

    /// <summary>A JSON or XML document.</summary>
    Code
}

/// <summary>
/// A value of a log entry besides the fixed columns.
/// </summary>
/// <param name="Name">The name of the property.</param>
/// <param name="Kind">How to show the value.</param>
/// <param name="Text">The value as text, not HTML encoded.</param>
/// <param name="Code">The formatted value, when <paramref name="Kind"/> is <see cref="LogPropertyKind.Code"/>.</param>
/// <param name="IsJson">Whether the value is JSON as it is shown; otherwise it is a string.</param>
/// <param name="IsWholeContent">Whether the value is all the log event properties, because they cannot be told apart.</param>
[Experimental("SERILOGUI001")]
public sealed record LogPropertyModel(
    string Name,
    LogPropertyKind Kind,
    string Text,
    CodeContent? Code,
    bool IsJson = false,
    bool IsWholeContent = false);

/// <summary>
/// A row of the log table.
/// </summary>
/// <param name="RowNo">The number of the row.</param>
/// <param name="Level">The log level.</param>
/// <param name="Timestamp">The timestamp in round-trip format.</param>
/// <param name="Message">The log message.</param>
/// <param name="Exception">The formatted exception, if there is one.</param>
/// <param name="ExceptionSummary">The class and message of an exception that is stored as JSON, on one line.</param>
/// <param name="ExceptionLine">What to show of the exception in the list: the summary, or the start of its text on one line.</param>
/// <param name="Columns">The additional columns, those with code last.</param>
/// <param name="Properties">The log event properties; a single one with all of them when they cannot be told apart.</param>
[Experimental("SERILOGUI001")]
public sealed record LogRowModel(
    int RowNo,
    string Level,
    string Timestamp,
    string Message,
    CodeContent? Exception,
    string? ExceptionSummary,
    string? ExceptionLine,
    IReadOnlyList<LogPropertyModel> Columns,
    IReadOnlyList<LogPropertyModel> Properties);

/// <summary>
/// The log table of a page.
/// </summary>
/// <param name="Query">The query the rows were fetched with.</param>
/// <param name="Rows">The rows of the page.</param>
/// <param name="Total">The number of log entries that match the query.</param>
/// <param name="TotalPages">The number of pages, at least one.</param>
/// <param name="SortDisabled">Whether the sort property can't be changed.</param>
/// <param name="ExpandDropdowns">Whether the dropdowns start expanded.</param>
[Experimental("SERILOGUI001")]
public sealed record LogTableModel(
    LogPageQuery Query,
    IReadOnlyList<LogRowModel> Rows,
    int Total,
    int TotalPages,
    bool SortDisabled,
    bool ExpandDropdowns);
