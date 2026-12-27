using System;
using System.Collections.Generic;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;
using Serilog.Ui.Core.Models;
using Serilog.Ui.Web.RazorUi;
using Xunit;
using static Serilog.Ui.Core.Models.SearchOptions;

namespace Serilog.Ui.Web.Tests.RazorUi;

[Trait("Ui-RazorUi", "Web")]
public class LogPageQueryTest
{
    private static readonly string[] Tables = ["a", "b"];

    private static readonly DateTime Now = new(2026, 1, 10, 12, 0, 0, DateTimeKind.Utc);

    private static LogPageQuery Parse(string queryString, params string[] disabledSortTables) =>
        LogPageQuery.Parse(new QueryCollection(QueryHelpers.ParseQuery(queryString)), Tables, disabledSortTables);

    [Fact]
    public void Empty_query_uses_the_defaults()
    {
        Parse("").Should().Be(new LogPageQuery("a", null, null, null, null, 1, 10, SortProperty.Timestamp, SortDirection.Desc));
    }

    [Theory]
    [InlineData("?table=b", "b")]
    [InlineData("?table=missing", "a")]
    [InlineData("?table=B", "a")]
    public void Table_is_one_of_the_registered_tables(string query, string expected)
    {
        Parse(query).Table.Should().Be(expected);
    }

    [Fact]
    public void No_registered_table_gives_an_empty_table()
    {
        var query = LogPageQuery.Parse(new QueryCollection(QueryHelpers.ParseQuery("?table=a")), [], []);

        query.Table.Should().BeEmpty();
        query.ToFetchLogsQuery(Now).DatabaseKey.Should().BeNull();
    }

    [Theory]
    [InlineData("?page=3", 3)]
    [InlineData("?page=0", 1)]
    [InlineData("?page=-2", 1)]
    [InlineData("?page=x", 1)]
    public void Page_is_at_least_one(string query, int expected)
    {
        Parse(query).Page.Should().Be(expected);
    }

    [Theory]
    [InlineData("2147483647", 10)]
    [InlineData("2147483647", 100)]
    [InlineData("9223372036854775807", 25)]
    public void Huge_page_is_clamped_so_that_row_numbers_fit_an_int(string page, int entries)
    {
        var fetch = Parse($"?page={page}&entriesPerPage={entries}").ToFetchLogsQuery(Now);

        var lastRow = ((long)fetch.Page + 1) * fetch.Count;
        lastRow.Should().BeLessThanOrEqualTo(int.MaxValue).And.BeGreaterThan(int.MaxValue - entries);
    }

    [Theory]
    [InlineData("10", 10)]
    [InlineData("25", 25)]
    [InlineData("50", 50)]
    [InlineData("100", 100)]
    [InlineData("7", 10)]
    [InlineData("x", 10)]
    public void Entries_per_page_is_one_of_the_allowed_values(string value, int expected)
    {
        Parse($"?entriesPerPage={value}").EntriesPerPage.Should().Be(expected);
    }

    [Theory]
    [InlineData("Verbose", "Verbose")]
    [InlineData("Debug", "Debug")]
    [InlineData("Information", "Information")]
    [InlineData("Warning", "Warning")]
    [InlineData("Error", "Error")]
    [InlineData("Fatal", "Fatal")]
    [InlineData("Nope", null)]
    [InlineData("null", null)]
    [InlineData("1", null)]
    public void Level_is_a_serilog_level(string value, string expected)
    {
        Parse($"?level={value}").Level.Should().Be(expected);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("junk")]
    [InlineData("")]
    public void Unreadable_date_is_no_date(string value)
    {
        var query = Parse($"?startDate={value}&endDate={value}");

        query.StartDate.Should().BeNull();
        query.EndDate.Should().BeNull();
    }

    [Theory]
    [InlineData("0001-01-01T00:00:00")]
    [InlineData("0001-01-01T00:00:00+14:00")]
    [InlineData("9999-12-31T23:59:59")]
    [InlineData("9999-12-31T23:59:59-14:00")]
    public void Extreme_dates_do_not_throw(string value)
    {
        var parse = () => Parse($"?startDate={Uri.EscapeDataString(value)}").ToFetchLogsQuery(Now);

        parse.Should().NotThrow();
    }

    [Fact]
    public void Date_is_read_as_utc()
    {
        var date = Parse("?startDate=2026-01-02T03:04:05.000Z").StartDate!.Value;

        date.Should().Be(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        date.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void Date_without_offset_is_server_local()
    {
        var date = Parse("?endDate=2026-01-02T03:04:05").EndDate!.Value;

        date.Should().Be(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Local).ToUniversalTime());
        date.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void Search_is_decoded_once()
    {
        Parse("?search=a%2Bb%25").Search.Should().Be("a+b%");
        Parse("?search=").Search.Should().BeNull();
    }

    [Theory]
    [InlineData("?sortOn=Level&sortBy=Asc", SortProperty.Level, SortDirection.Asc)]
    [InlineData("?sortOn=99&sortBy=0", SortProperty.Timestamp, SortDirection.Desc)]
    [InlineData("?sortOn=1", SortProperty.Timestamp, SortDirection.Desc)]
    [InlineData("?sortOn=Level,Message&sortBy=nope", SortProperty.Timestamp, SortDirection.Desc)]
    public void Sort_values_are_defined_names(string query, SortProperty sortOn, SortDirection sortBy)
    {
        var result = Parse(query);

        result.SortOn.Should().Be(sortOn);
        result.SortBy.Should().Be(sortBy);
    }

    [Fact]
    public void Sort_property_is_fixed_for_tables_that_cannot_sort()
    {
        Parse("?table=b&sortOn=Level", "b").SortOn.Should().Be(SortProperty.Timestamp);
        Parse("?table=a&sortOn=Level", "b").SortOn.Should().Be(SortProperty.Level);
    }

    [Fact]
    public void Start_after_end_is_an_invalid_range()
    {
        Parse("?startDate=2026-01-02T00:00:00Z&endDate=2026-01-01T00:00:00Z").HasInvalidDateRange.Should().BeTrue();
        Parse("?startDate=2026-01-01T00:00:00Z&endDate=2026-01-01T00:00:00Z").HasInvalidDateRange.Should().BeFalse();
        Parse("?startDate=2026-01-02T00:00:00Z").HasInvalidDateRange.Should().BeFalse();
    }

    [Fact]
    public void Query_string_holds_only_the_table_and_non_default_values()
    {
        Parse("").ToQueryString().Should().Be("?table=a");
        Parse("?sortBy=Asc&page=2&level=Error&table=b").ToQueryString().Should().Be("?table=b&level=Error&page=2&sortBy=Asc");
    }

    [Fact]
    public void Query_string_round_trips()
    {
        var original = new LogPageQuery("b", "Error", "a+b% &=#é",
            new DateTime(2026, 1, 2, 3, 4, 5, 678, DateTimeKind.Utc).AddTicks(9),
            new DateTime(2026, 2, 3, 4, 5, 6, DateTimeKind.Utc),
            4, 50, SortProperty.Message, SortDirection.Asc);

        Parse(original.ToQueryString()).Should().Be(original);
    }

    [Fact]
    public void To_fetch_logs_query_matches_the_api_parser()
    {
        var values = new Dictionary<string, StringValues>
        {
            ["level"] = "Error",
            ["search"] = "a+b",
            ["startDate"] = "2026-01-02T03:04:05.000Z",
            ["endDate"] = "2026-03-04T05:06:07.000Z",
            ["page"] = "3",
            ["sortOn"] = "Level",
            ["sortBy"] = "Asc"
        };
        var page = new Dictionary<string, StringValues>(values) { ["table"] = "b", ["entriesPerPage"] = "25" };
        var api = new Dictionary<string, StringValues>(values) { ["key"] = "b", ["count"] = "25" };

        var actual = LogPageQuery.Parse(new QueryCollection(page), Tables, []).ToFetchLogsQuery(Now);
        var expected = FetchLogsQuery.ParseQuery(api);

        actual.Should().BeEquivalentTo(expected);
        actual.StartDate!.Value.Kind.Should().Be(expected.StartDate!.Value.Kind).And.Be(DateTimeKind.Local);
        actual.EndDate!.Value.Kind.Should().Be(expected.EndDate!.Value.Kind).And.Be(DateTimeKind.Local);
    }

    [Theory]
    [InlineData("15m", TimeRange.QuarterHour)]
    [InlineData("1h", TimeRange.Hour)]
    [InlineData("24h", TimeRange.Day)]
    [InlineData("7d", TimeRange.Week)]
    [InlineData("", null)]
    [InlineData("custom", null)]
    [InlineData("Hour", null)]
    [InlineData("1H", null)]
    [InlineData("0", null)]
    public void Range_parses_known_values_and_ignores_others(string value, TimeRange? expected)
    {
        var query = Parse($"?range={value}");

        query.Range.Should().Be(expected);
        query.ToQueryString().Should().Be(expected is null ? "?table=a" : $"?table=a&range={value}");
    }

    [Theory]
    [InlineData("startDate=2026-01-02T00:00:00Z", null)]
    [InlineData("endDate=2026-01-02T00:00:00Z", null)]
    [InlineData("startDate=never&endDate=", TimeRange.Hour)]
    public void Range_is_dropped_when_dates_are_given(string dates, TimeRange? expected)
    {
        Parse($"?range=1h&{dates}").Range.Should().Be(expected);
    }

    [Theory]
    [InlineData("15m", "2026-01-10T11:45:00Z")]
    [InlineData("1h", "2026-01-10T11:00:00Z")]
    [InlineData("24h", "2026-01-09T12:00:00Z")]
    [InlineData("7d", "2026-01-03T12:00:00Z")]
    public void Range_becomes_a_start_date_from_the_given_time(string range, string expected)
    {
        var fetch = Parse($"?range={range}").ToFetchLogsQuery(Now);

        fetch.StartDate!.Value.Kind.Should().Be(DateTimeKind.Local);
        fetch.StartDate.Value.ToUniversalTime().Should().Be(DateTimeOffset.Parse(expected).UtcDateTime);
        fetch.EndDate.Should().BeNull();
    }
}
