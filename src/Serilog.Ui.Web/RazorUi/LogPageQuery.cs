using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Primitives;
using Serilog.Ui.Core.Models;
using static Serilog.Ui.Core.Models.SearchOptions;

namespace Serilog.Ui.Web.RazorUi;

/// <summary>
/// A period that ends now.
/// </summary>
[Experimental("SERILOGUI001")]
public enum TimeRange
{
    /// <summary>The last 15 minutes.</summary>
    QuarterHour,

    /// <summary>The last hour.</summary>
    Hour,

    /// <summary>The last 24 hours.</summary>
    Day,

    /// <summary>The last 7 days.</summary>
    Week
}

/// <summary>
/// What a log page shows, as given by its URL.
/// </summary>
/// <param name="Table">The table key; empty when no table is registered.</param>
/// <param name="Level">The log level filter.</param>
/// <param name="Search">The search filter.</param>
/// <param name="StartDate">The earliest timestamp, in UTC.</param>
/// <param name="EndDate">The latest timestamp, in UTC.</param>
/// <param name="Page">The one-based page number.</param>
/// <param name="EntriesPerPage">The number of rows on a page.</param>
/// <param name="SortOn">The property to sort on.</param>
/// <param name="SortBy">The sort direction.</param>
/// <param name="Range">The period to show, when there is no start and end date.</param>
[Experimental("SERILOGUI001")]
public sealed record LogPageQuery(
    string Table,
    string? Level,
    string? Search,
    DateTime? StartDate,
    DateTime? EndDate,
    int Page,
    int EntriesPerPage,
    SortProperty SortOn,
    SortDirection SortBy,
    TimeRange? Range = null)
{
    private const int DefaultEntriesPerPage = 10;

    internal static readonly int[] EntriesPerPageValues = [10, 25, 50, 100];

    internal static readonly string[] Levels = ["Verbose", "Debug", "Information", "Warning", "Error", "Fatal"];

    // as written in the URL
    private static readonly Dictionary<string, TimeRange> Ranges = new()
    {
        ["15m"] = TimeRange.QuarterHour,
        ["1h"] = TimeRange.Hour,
        ["24h"] = TimeRange.Day,
        ["7d"] = TimeRange.Week
    };

    /// <summary>
    /// Gets whether the start date is after the end date.
    /// </summary>
    public bool HasInvalidDateRange => StartDate > EndDate;

    /// <summary>
    /// Reads the query of a page URL. A value that is missing or not allowed is replaced by its default.
    /// </summary>
    /// <param name="query">The query of the URL.</param>
    /// <param name="tables">The registered table keys; the first one is the default.</param>
    /// <param name="disabledSortTables">The table keys that can't change the sort property.</param>
    public static LogPageQuery Parse(IQueryCollection query, IReadOnlyList<string> tables, IEnumerable<string> disabledSortTables)
    {
        var table = Value(query, "table");
        if (table is null || !tables.Contains(table)) table = tables.Count > 0 ? tables[0] : string.Empty;

        var level = Value(query, "level");
        var search = Value(query, "search");
        var startDate = ParseDate(Value(query, "startDate"));
        var endDate = ParseDate(Value(query, "endDate"));

        var entriesPerPage = int.TryParse(Value(query, "entriesPerPage"), out var entries) && EntriesPerPageValues.Contains(entries)
            ? entries
            : DefaultEntriesPerPage;

        // providers compute row numbers up to page * count as int
        var page = long.TryParse(Value(query, "page"), out var number)
            ? (int)Math.Clamp(number, 1, int.MaxValue / entriesPerPage)
            : 1;

        var sortOn = disabledSortTables.Contains(table)
            ? SortProperty.Timestamp
            : ParseName(Value(query, "sortOn"), SortProperty.Timestamp);

        return new LogPageQuery(
            table,
            Levels.Contains(level) ? level : null,
            string.IsNullOrEmpty(search) ? null : search,
            startDate,
            endDate,
            page,
            entriesPerPage,
            sortOn,
            ParseName(Value(query, "sortBy"), SortDirection.Desc),
            startDate is null && endDate is null && Ranges.TryGetValue(Value(query, "range") ?? string.Empty, out var range)
                ? range
                : null);
    }

    /// <summary>
    /// Writes the query of a page URL, leaving out the values that are the default.
    /// </summary>
    public string ToQueryString()
    {
        var builder = new StringBuilder("?table=").Append(Uri.EscapeDataString(Table));

        Append("level", Level);
        Append("search", Search);
        Append("range", Ranges.FirstOrDefault(range => range.Value == Range).Key);
        Append("startDate", StartDate?.ToString("O", CultureInfo.InvariantCulture));
        Append("endDate", EndDate?.ToString("O", CultureInfo.InvariantCulture));
        if (Page != 1) Append("page", Page.ToString(CultureInfo.InvariantCulture));
        if (EntriesPerPage != DefaultEntriesPerPage) Append("entriesPerPage", EntriesPerPage.ToString(CultureInfo.InvariantCulture));
        if (SortOn != SortProperty.Timestamp) Append("sortOn", SortOn.ToString());
        if (SortBy != SortDirection.Desc) Append("sortBy", SortBy.ToString());

        return builder.ToString();

        void Append(string name, string? value)
        {
            if (value is not null) builder.Append('&').Append(name).Append('=').Append(Uri.EscapeDataString(value));
        }
    }

    /// <summary>
    /// Creates the query for the data providers.
    /// </summary>
    /// <param name="utcNow">The time at which <see cref="Range"/> ends, in UTC.</param>
    public FetchLogsQuery ToFetchLogsQuery(DateTime utcNow) => FetchLogsQuery.Create(
        Page,
        EntriesPerPage,
        Table.Length == 0 ? null : Table,
        Level,
        Search,
        // providers get local dates, as from FetchLogsQuery.ParseQuery: not all of them convert the dates
        (StartDate ?? RangeStart(utcNow))?.ToLocalTime(),
        EndDate?.ToLocalTime(),
        SortOn,
        SortBy);

    private DateTime? RangeStart(DateTime utcNow) => Range switch
    {
        TimeRange.QuarterHour => utcNow.AddMinutes(-15),
        TimeRange.Hour => utcNow.AddHours(-1),
        TimeRange.Day => utcNow.AddDays(-1),
        TimeRange.Week => utcNow.AddDays(-7),
        _ => null
    };

    private static string? Value(IQueryCollection query, string key) =>
        query.TryGetValue(key, out StringValues values) && values.Count > 0 ? values[0] : null;

    // only the names: Enum.TryParse would accept numbers and lists too
    private static T ParseName<T>(string? value, T fallback) where T : struct, Enum =>
        Enum.GetNames<T>().Contains(value) ? Enum.Parse<T>(value!) : fallback;

    private static DateTime? ParseDate(string? value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out var date)
            ? date
            : null;
}
