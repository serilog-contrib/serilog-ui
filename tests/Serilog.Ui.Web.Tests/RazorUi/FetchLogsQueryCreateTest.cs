using System;
using FluentAssertions;
using Serilog.Ui.Core.Models;
using Xunit;
using static Serilog.Ui.Core.Models.SearchOptions;

namespace Serilog.Ui.Web.Tests.RazorUi;

[Trait("Ui-RazorUi", "Web")]
public class FetchLogsQueryCreateTest
{
    [Fact]
    public void Create_uses_one_based_page_and_keeps_values()
    {
        var start = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var query = FetchLogsQuery.Create(3, 25, "db", "Error", "text", start, null, SortProperty.Level, SortDirection.Asc);

        query.CurrentPage.Should().Be(3);
        query.Page.Should().Be(2); // providers use a zero-based page
        query.Count.Should().Be(25);
        query.DatabaseKey.Should().Be("db");
        query.Level.Should().Be("Error");
        query.SearchCriteria.Should().Be("text");
        query.StartDate.Should().Be(start);
        query.EndDate.Should().BeNull();
        query.SortOn.Should().Be(SortProperty.Level);
        query.SortBy.Should().Be(SortDirection.Asc);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 0)]
    public void Create_rejects_values_below_one(int page, int count)
        => FluentActions.Invoking(() => FetchLogsQuery.Create(page, count)).Should().Throw<ArgumentOutOfRangeException>();
}
