using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Playwright;
using Serilog.Ui.Core.Models;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace Serilog.Ui.Web.Browser.Tests;

[Trait("Ui-RazorUi", "Browser")]
public class SearchTest : IClassFixture<BrowserHost>, IAsyncLifetime
{
    private readonly BrowserHost _host;
    private readonly List<IPage> _pages = [];
    private readonly List<string> _scriptErrors = [];

    public SearchTest(BrowserHost host)
    {
        _host = host;
        _host.Provider.Logs = [Log(0, "first message"), Log(1, "second message")];
        _host.Provider.Total = 60;
        _host.Provider.Delay = TimeSpan.Zero;
        _host.Provider.Exception = null;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var page in _pages) await page.Context.DisposeAsync();

        _scriptErrors.Should().BeEmpty();
    }

    [Fact]
    public async Task Opening_a_bookmark_fills_the_form_and_loads_matching_logs()
    {
        var page = await OpenAsync("?table=fake&level=Error&page=2");

        await Expect(page.Locator("#filter-table")).ToHaveValueAsync("fake");
        await Expect(page.Locator("[name=level][value='Error']")).ToBeCheckedAsync();
        await Expect(page.Locator(".paging [aria-current=page]")).ToHaveTextAsync("2");
        _host.Provider.LastQuery!.Level.Should().Be("Error");
        _host.Provider.LastQuery.CurrentPage.Should().Be(2);
    }

    [Fact]
    public async Task A_bookmark_with_values_that_are_not_allowed_shows_the_canonical_url()
    {
        var page = await OpenAsync("?table=nope&level=loud&entriesPerPage=7&startDate=never");

        await Expect(page).ToHaveURLAsync(Url("?table=fake"));
        await Expect(page.Locator("#filter-table")).ToHaveValueAsync("fake");
        await Expect(page.Locator("[name=level][value='']")).ToBeCheckedAsync();
        await Expect(page.Locator("#filter-start-date")).ToHaveValueAsync("");
    }

    [Fact]
    public async Task Typing_waits_700_ms_and_enter_submits_at_once()
    {
        var page = await OpenAsync();
        var search = page.Locator("#filter-search");
        var calls = _host.Provider.CallCount;

        var watch = Stopwatch.StartNew();
        await search.PressSequentiallyAsync("abc", new() { Delay = 100 });
        await WaitForCallsAsync(calls + 1);

        // the last key is pressed 200 ms after the first one at the earliest
        watch.ElapsedMilliseconds.Should().BeGreaterThanOrEqualTo(850);
        await Task.Delay(1000);
        _host.Provider.CallCount.Should().Be(calls + 1);
        _host.Provider.LastQuery!.SearchCriteria.Should().Be("abc");

        // timed in the page, so a slow test run does not count
        await page.EvaluateAsync("""
            () => {
                addEventListener('keydown', (event) => { if (event.key === 'Enter') window.enterAt = performance.now() }, true)
                const send = window.fetch
                window.fetch = (...request) => { window.requestAt = performance.now(); return send(...request) }
            }
            """);
        await search.PressSequentiallyAsync("d");
        await search.PressAsync("Enter");
        await WaitForCallsAsync(calls + 2);

        // without the submit, the request would leave only when the 700 ms pause ends
        (await page.EvaluateAsync<double>("() => window.requestAt - window.enterAt")).Should().BeLessThan(600);
        _host.Provider.LastQuery.SearchCriteria.Should().Be("abcd");
        // the typing timer must not fire after enter
        await Task.Delay(1000);
        _host.Provider.CallCount.Should().Be(calls + 2);
    }

    [Fact]
    public async Task Typing_keeps_focus_and_cursor_while_the_table_reloads()
    {
        var page = await OpenAsync();
        var search = page.Locator("#filter-search");
        await search.PressSequentiallyAsync("abcd");
        await search.PressAsync("ArrowLeft");
        await search.PressAsync("ArrowLeft");

        _host.Provider.Logs = [Log(0, "reloaded")];
        await Expect(page.Locator(".log-table .message")).ToHaveTextAsync(["reloaded"]);
        await page.Keyboard.TypeAsync("X");

        await Expect(search).ToBeFocusedAsync();
        await Expect(search).ToHaveValueAsync("abXcd");
    }

    [Fact]
    public async Task Changing_a_filter_resets_page_to_1()
    {
        var page = await OpenAsync("?table=fake&page=5");

        await page.CheckAsync("[name=level][value=Warning]");

        await Expect(page).ToHaveURLAsync(Url("?table=fake&level=Warning"));
        await Expect(page.Locator(".log-table tbody tr")).ToHaveCountAsync(2);
        await Expect(page.Locator(".paging [aria-current=page]")).ToHaveTextAsync("1");
        _host.Provider.LastQuery!.Level.Should().Be("Warning");
    }

    [Fact]
    public async Task Paging_page_size_and_sort_update_the_url()
    {
        var page = await OpenAsync();

        await page.ClickAsync(".paging a[data-page='2']");
        await Expect(page).ToHaveURLAsync(Url("?table=fake&page=2"));
        await Expect(page.Locator(".paging [aria-current=page]")).ToHaveTextAsync("2");
        await Expect(page.Locator(".paging [aria-current=page]")).ToBeFocusedAsync();

        await page.SelectOptionAsync("#filter-sort", new SelectOptionValue { Label = "Oldest first" });
        await Expect(page).ToHaveURLAsync(Url("?table=fake&page=2&sortBy=Asc"));

        await page.SelectOptionAsync("#filter-sort", "Level:Asc");
        await Expect(page).ToHaveURLAsync(Url("?table=fake&page=2&sortOn=Level&sortBy=Asc"));

        // selecting by script does not focus, a user does
        await page.FocusAsync("#entries-per-page");
        await page.SelectOptionAsync("#entries-per-page", "25");
        await Expect(page).ToHaveURLAsync(Url("?table=fake&entriesPerPage=25&sortOn=Level&sortBy=Asc"));
        await Expect(page.Locator("#entries-per-page")).ToBeFocusedAsync();

        await page.FillAsync("#go-to-page", "3");
        await page.PressAsync("#go-to-page", "Enter");
        await Expect(page).ToHaveURLAsync(Url("?table=fake&page=3&entriesPerPage=25&sortOn=Level&sortBy=Asc"));
        await Expect(page.Locator("#go-to-page")).ToHaveValueAsync("3");
        _host.Provider.LastQuery!.CurrentPage.Should().Be(3);
        _host.Provider.LastQuery.Count.Should().Be(25);
        _host.Provider.LastQuery.SortOn.Should().Be(SearchOptions.SortProperty.Level);
        _host.Provider.LastQuery.SortBy.Should().Be(SearchOptions.SortDirection.Asc);
    }

    [Fact]
    public async Task The_next_link_keeps_the_focus_so_the_keyboard_can_page_on()
    {
        var page = await OpenAsync();
        var next = page.GetByRole(AriaRole.Link, new() { Name = "Next" });
        await next.FocusAsync();

        await page.Keyboard.PressAsync("Enter");
        await Expect(page.Locator(".paging [aria-current=page]")).ToHaveTextAsync("2");
        await Expect(next).ToBeFocusedAsync();

        await page.Keyboard.PressAsync("Enter");
        await Expect(page).ToHaveURLAsync(Url("?table=fake&page=3"));
    }

    [Fact]
    public async Task Ctrl_click_on_a_page_link_is_left_to_the_browser()
    {
        var page = await OpenAsync();

        var opened = await page.Context.RunAndWaitForPageAsync(() =>
            page.ClickAsync(".paging a[data-page='2']", new() { Modifiers = [KeyboardModifier.Control] }));

        await Expect(opened).ToHaveURLAsync(Url("?table=fake&page=2"));
        await Expect(page).ToHaveURLAsync(Url("?table=fake"));
    }

    [Fact]
    public async Task Back_and_forward_restore_url_form_and_rows()
    {
        var page = await OpenAsync("?table=fake");
        _host.Provider.Logs = [Log(0, "warnings only")];
        await page.CheckAsync("[name=level][value=Warning]");
        await Expect(page.Locator(".log-table .message")).ToHaveTextAsync(["warnings only"]);

        _host.Provider.Logs = [Log(0, "everything")];
        await page.GoBackAsync();

        await Expect(page).ToHaveURLAsync(Url("?table=fake"));
        await Expect(page.Locator("[name=level][value='']")).ToBeCheckedAsync();
        await Expect(page.Locator(".log-table .message")).ToHaveTextAsync(["everything"]);
        _host.Provider.LastQuery!.Level.Should().BeNull();

        _host.Provider.Logs = [Log(0, "warnings again")];
        await page.GoForwardAsync();

        await Expect(page).ToHaveURLAsync(Url("?table=fake&level=Warning"));
        await Expect(page.Locator("[name=level][value='Warning']")).ToBeCheckedAsync();
        await Expect(page.Locator(".log-table .message")).ToHaveTextAsync(["warnings again"]);
        _host.Provider.LastQuery.Level.Should().Be("Warning");
    }

    [Fact]
    public async Task Back_cancels_the_typing_timer()
    {
        var page = await OpenAsync("?table=fake");
        await page.CheckAsync("[name=level][value=Warning]");
        await Expect(page).ToHaveURLAsync(Url("?table=fake&level=Warning"));
        var calls = _host.Provider.CallCount;

        await page.Locator("#filter-search").PressSequentiallyAsync("abc");
        await page.GoBackAsync();
        await WaitForCallsAsync(calls + 1);
        await Task.Delay(1000);

        _host.Provider.CallCount.Should().Be(calls + 1);
        await Expect(page).ToHaveURLAsync(Url("?table=fake"));
        await Expect(page.Locator("#filter-search")).ToHaveValueAsync("");
    }

    [Fact]
    public async Task Reset_keeps_only_the_first_table()
    {
        var page = await OpenAsync("?table=fake&level=Error&search=x&startDate=2026-01-01T00:00:00Z&page=2&entriesPerPage=25&sortBy=Asc");
        var calls = _host.Provider.CallCount;
        await page.Locator("#filter-search").PressSequentiallyAsync("abc");

        await page.ClickAsync("[data-action=reset]");

        await Expect(page).ToHaveURLAsync(Url("?table=fake"));
        await Expect(page.Locator("[name=level][value='']")).ToBeCheckedAsync();
        await Expect(page.Locator("#filter-search")).ToHaveValueAsync("");
        await Expect(page.Locator("#filter-start-date")).ToHaveValueAsync("");
        await Expect(page.Locator("#entries-per-page")).ToHaveValueAsync("10");
        // the typing timer must not fire after reset
        await Task.Delay(1000);
        _host.Provider.CallCount.Should().Be(calls + 1);
    }

    [Fact]
    public async Task Older_response_does_not_replace_newer_one()
    {
        var page = await OpenAsync();
        var requests = 0;
        var olderAnswered = new TaskCompletionSource();
        await page.RouteAsync("**/ui/logs**", async route =>
        {
            if (++requests > 1)
            {
                await route.ContinueAsync();
                return;
            }

            await Task.Delay(1000);
            await route.FulfillAsync(new()
            {
                ContentType = "text/html",
                Body = "<section data-canonical-query=\"?table=fake&level=Debug\"><p id=\"older\">older</p></section>"
            });
            olderAnswered.SetResult();
        });

        await page.RunAndWaitForRequestAsync(async () => await page.CheckAsync("[name=level][value=Debug]"), "**/ui/logs**");
        _host.Provider.Logs = [Log(0, "newer")];
        await page.CheckAsync("[name=level][value=Error]");

        await Expect(page.Locator(".log-table .message")).ToHaveTextAsync(["newer"]);
        await olderAnswered.Task;
        await Task.Delay(500);
        await Expect(page.Locator(".log-table .message")).ToHaveTextAsync(["newer"]);
        await Expect(page.Locator("#older")).ToHaveCountAsync(0);
        await Expect(page).ToHaveURLAsync(Url("?table=fake&level=Error"));
    }

    [Fact]
    public async Task Search_text_with_plus_percent_and_ampersand_round_trips()
    {
        const string text = "a+b%&c d#e";
        var page = await OpenAsync();

        await page.FillAsync("#filter-search", text);
        await page.PressAsync("#filter-search", "Enter");

        await Expect(page).ToHaveURLAsync(new Regex("search="));
        await Expect(page.Locator("[aria-busy]")).ToHaveCountAsync(0);
        _host.Provider.LastQuery!.SearchCriteria.Should().Be(text);

        await page.ReloadAsync();
        await Expect(page.Locator("#filter-search")).ToHaveValueAsync(text);
        await Expect(page.Locator(".log-table")).ToBeVisibleAsync();
        _host.Provider.LastQuery.SearchCriteria.Should().Be(text);
    }

    [Fact]
    public async Task Dates_are_sent_as_utc()
    {
        var page = await OpenAsync(timeZone: "Asia/Kolkata");

        await page.CheckAsync("[name=range][value=custom]");
        await page.FillAsync("#filter-start-date", "2026-01-15T10:00");

        await Expect(page).ToHaveURLAsync(Url("?table=fake&startDate=2026-01-15T04%3A30%3A00.0000000Z"));
        _host.Provider.LastQuery!.StartDate!.Value.ToUniversalTime()
            .Should().Be(new DateTime(2026, 1, 15, 4, 30, 0, DateTimeKind.Utc));

        await page.ReloadAsync();
        await Expect(page.Locator("#filter-start-date")).ToHaveValueAsync("2026-01-15T10:00");
    }

    [Fact]
    public async Task Times_are_shown_in_the_time_zone_of_the_browser()
    {
        var page = await OpenAsync(timeZone: "Asia/Kolkata");

        var first = page.Locator(".log-table tbody tr").First;

        // logged at 20:15:30 UTC
        await Expect(first.Locator("time")).ToHaveTextAsync("2026-01-03 01:45:30");
    }

    [Fact]
    public async Task Server_error_shows_the_error_panel_and_recovers()
    {
        _host.Provider.Exception = new InvalidOperationException("<b>broken</b>");
        var url = await _host.StartAppAsync(environment: "Development");
        var page = await NewPageAsync();
        await page.GotoAsync($"{url}/?table=fake");

        await Expect(page.Locator("#logs .error-panel h2")).ToHaveTextAsync("An error occurred");
        await Expect(page.Locator("#logs .error-panel p").First).ToHaveTextAsync("<b>broken</b>");

        _host.Provider.Exception = null;
        await page.ClickAsync("#filter-form [type=submit]");

        await Expect(page.Locator(".log-table tbody tr")).ToHaveCountAsync(2);
        await Expect(page.Locator(".error-panel")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData(502, "The logs could not be loaded (HTTP 502)")]
    [InlineData(200, "The logs could not be loaded (HTTP 200)")]
    public async Task A_response_that_is_not_a_fragment_is_not_inserted(int status, string title)
    {
        var page = await OpenAsync();
        await page.RouteAsync("**/ui/logs**", route => route.FulfillAsync(new()
        {
            Status = status,
            ContentType = "text/html",
            Body = "<h1 id=\"foreign\">sign in</h1>"
        }));

        await page.CheckAsync("[name=level][value=Error]");

        await Expect(page.Locator("#logs .error-panel h2")).ToHaveTextAsync(title);
        await Expect(page.Locator("#foreign")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task A_request_that_fails_shows_an_error()
    {
        var page = await OpenAsync();
        await page.RouteAsync("**/ui/logs**", route => route.AbortAsync());

        await page.CheckAsync("[name=level][value=Error]");

        await Expect(page.Locator("#logs .error-panel h2")).ToHaveTextAsync("The logs could not be loaded");
    }

    [Fact]
    public async Task A_403_shows_access_denied_and_removes_the_logs()
    {
        var page = await OpenAsync();
        await Expect(page.Locator("#access-denied")).ToBeHiddenAsync();
        await page.RouteAsync("**/ui/logs**", route => route.FulfillAsync(new() { Status = 403 }));

        await page.CheckAsync("[name=level][value=Error]");

        await Expect(page.Locator("#access-denied")).ToBeVisibleAsync();
        await Expect(page.Locator(".log-table")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task A_blocked_page_sends_no_fragment_request()
    {
        var page = await NewPageAsync();
        var fragments = 0;
        page.Request += (_, request) =>
        {
            if (request.Url.Contains("/ui/")) fragments++;
        };
        await page.RouteAsync(Url(""), async route =>
        {
            var response = await route.FetchAsync();
            var body = await response.TextAsync();
            await route.FulfillAsync(new() { Response = response, Body = body.Replace("data-blocked=\"false\"", "data-blocked=\"true\"") });
        });

        await page.GotoAsync(Url(""), new() { WaitUntil = WaitUntilState.NetworkIdle });

        await Expect(page.Locator("#access-denied")).ToBeVisibleAsync();
        fragments.Should().Be(0);
    }

    [Fact]
    public async Task A_year_beyond_9999_is_flagged_and_breaks_nothing()
    {
        var page = await OpenAsync("?table=fake");
        await page.CheckAsync("[name=range][value=custom]");
        var start = page.Locator("#filter-start-date");
        var calls = _host.Provider.CallCount;

        // what typing a fifth digit of the year leaves in the field
        await start.EvaluateAsync("""
            (field) => {
                field.value = '20260-01-15T10:00'
                field.dispatchEvent(new Event('input', { bubbles: true }))
            }
            """);
        await Task.Delay(1000);

        _host.Provider.CallCount.Should().Be(calls);
        (await start.EvaluateAsync<bool>("(field) => field.matches(':invalid')")).Should().BeTrue();

        await page.ClickAsync(".paging a[data-page='2']");
        await Expect(page).ToHaveURLAsync(Url("?table=fake&page=2"));
        await page.CheckAsync("[name=level][value=Error]");
        await Expect(page).ToHaveURLAsync(Url("?table=fake&level=Error"));
        await page.FillAsync("#filter-search", "abc");
        await Expect(page).ToHaveURLAsync(Url("?table=fake&level=Error&search=abc"));
        await page.ClickAsync("[data-action=reset]");
        await Expect(page).ToHaveURLAsync(Url("?table=fake"));
        await Expect(start).ToHaveValueAsync("");
    }

    [Theory]
    [InlineData("link", "?table=fake&search=abc")]
    [InlineData("go to page", "?table=fake&search=abc")]
    [InlineData("sort", "?table=fake&search=abc&sortBy=Asc")]
    [InlineData("page size", "?table=fake&search=abc&entriesPerPage=25")]
    public async Task A_change_of_the_table_while_typing_shows_page_1_of_the_new_search(string control, string expected)
    {
        var page = await OpenAsync("?table=fake&page=3");

        await page.Locator("#filter-search").PressSequentiallyAsync("abc");
        switch (control)
        {
            case "link":
                await page.ClickAsync(".paging a[data-page='2']");
                break;
            case "go to page":
                await page.FillAsync("#go-to-page", "4");
                await page.PressAsync("#go-to-page", "Enter");
                break;
            case "sort":
                await page.SelectOptionAsync("#filter-sort", "Timestamp:Asc");
                break;
            default:
                await page.SelectOptionAsync("#entries-per-page", "25");
                break;
        }

        await Expect(page).ToHaveURLAsync(Url(expected));
        await Expect(page.Locator("[aria-busy]")).ToHaveCountAsync(0);
        _host.Provider.LastQuery!.CurrentPage.Should().Be(1);
        _host.Provider.LastQuery.SearchCriteria.Should().Be("abc");
    }

    [Theory]
    // the cursor is put between the digits before the reload
    [InlineData("13", 1, "2", "123")]
    // committed with no key typed after the reload
    [InlineData("3", 0, "", "3")]
    public async Task A_half_typed_page_number_survives_a_reload_of_the_table(
        string typed, int stepsBack, string typedAfter, string expected)
    {
        _host.Provider.Total = 6000;
        var page = await OpenAsync("?table=fake");
        var goToPage = page.Locator("#go-to-page");
        _host.Provider.Delay = TimeSpan.FromSeconds(1);
        _host.Provider.Logs = [Log(0, "reloaded")];
        var calls = _host.Provider.CallCount;

        await page.CheckAsync("[name=level][value=Error]");
        await goToPage.FillAsync("");
        await goToPage.PressSequentiallyAsync(typed);
        for (var step = 0; step < stepsBack; step++) await goToPage.PressAsync("ArrowLeft");
        await Expect(page.Locator(".log-table .message")).ToHaveTextAsync(["reloaded"]);

        _host.Provider.CallCount.Should().Be(calls + 1);
        await Expect(page).ToHaveURLAsync(Url("?table=fake&level=Error"));
        await Expect(goToPage).ToBeFocusedAsync();
        await Expect(goToPage).ToHaveValueAsync(typed);

        _host.Provider.Delay = TimeSpan.Zero;
        await page.Keyboard.TypeAsync(typedAfter);
        await Expect(goToPage).ToHaveValueAsync(expected);
        await page.Keyboard.PressAsync("Enter");

        await Expect(page).ToHaveURLAsync(Url($"?table=fake&level=Error&page={expected}"));
        await Expect(page.Locator("[aria-busy]")).ToHaveCountAsync(0);
        _host.Provider.LastQuery!.CurrentPage.Should().Be(int.Parse(expected));
    }

    [Fact]
    public async Task Repeating_a_search_adds_no_history_entry()
    {
        var page = await OpenAsync("?table=fake");
        await page.CheckAsync("[name=range][value=custom]");
        await page.FillAsync("#filter-start-date", "2026-01-15T10:00");
        await page.FillAsync("#filter-search", "a b");
        await page.PressAsync("#filter-search", "Enter");
        // a pattern: an expected string with %20 is unescaped before it is compared
        await Expect(page).ToHaveURLAsync(new Regex("search=a%20b&startDate=2026-01-15T10%3A00%3A00.0000000Z$"));
        var entries = await page.EvaluateAsync<int>("() => history.length");
        var calls = _host.Provider.CallCount;

        await page.PressAsync("#filter-search", "Enter");
        await WaitForCallsAsync(calls + 1);

        (await page.EvaluateAsync<int>("() => history.length")).Should().Be(entries);
    }

    [Theory]
    // a part of a second, which the field does not show
    [InlineData("UTC", "2026-01-15T10%3A00%3A00.5000000Z")]
    // 01:30 happens twice in London that night; this is the second one
    [InlineData("Europe/London", "2026-10-25T01%3A30%3A00.0000000Z")]
    public async Task A_change_of_another_filter_keeps_the_date(string timeZone, string date)
    {
        var page = await OpenAsync($"?table=fake&startDate={date}", timeZone);

        await page.CheckAsync("[name=level][value=Error]");

        await Expect(page).ToHaveURLAsync(Url($"?table=fake&level=Error&startDate={date}"));
    }

    [Fact]
    public async Task The_form_shows_the_dates_that_were_searched()
    {
        var page = await NewPageAsync();
        await page.RouteAsync("**/ui/logs**", async route =>
        {
            // after the form is filled from the URL as written
            await Task.Delay(500);
            await route.FulfillAsync(new()
            {
                ContentType = "text/html",
                Body = "<section data-canonical-query=\"?table=fake&startDate=2026-01-01T12%3A00%3A00.0000000Z\"></section>"
            });
        });

        await page.GotoAsync(Url("?table=fake&startDate=2026-01-01"));

        await Expect(page.Locator("#filter-start-date")).ToHaveValueAsync("2026-01-01T12:00");
    }

    [Fact]
    public async Task Filters_that_failed_to_load_are_requested_again_with_the_next_logs()
    {
        var page = await NewPageAsync();
        var failing = true;
        await page.RouteAsync("**/ui/filters", route => failing ? route.AbortAsync() : route.ContinueAsync());
        await page.GotoAsync(Url("?table=fake"));
        await Expect(page.Locator("#filters .error-panel")).ToBeVisibleAsync();
        await Expect(page.Locator(".log-table")).ToBeVisibleAsync();

        failing = false;
        await page.ClickAsync(".paging a[data-page='2']");

        await Expect(page.Locator("#filter-form")).ToBeVisibleAsync();
        await Expect(page.Locator("#filters .error-panel")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task A_403_for_the_filters_shows_access_denied_until_both_load()
    {
        var page = await NewPageAsync();
        var denied = true;
        await page.RouteAsync("**/ui/filters", route =>
            denied ? route.FulfillAsync(new() { Status = 403 }) : route.ContinueAsync());
        // the logs answer last
        await page.RouteAsync("**/ui/logs**", async route =>
        {
            await Task.Delay(500);
            await route.ContinueAsync();
        });
        await page.GotoAsync(Url("?table=fake"));
        await Expect(page.Locator(".log-table")).ToBeVisibleAsync();

        await Expect(page.Locator("#access-denied")).ToBeVisibleAsync();

        denied = false;
        await page.ClickAsync(".paging a[data-page='2']");
        await Expect(page.Locator("#filter-form")).ToBeVisibleAsync();
        await Expect(page.Locator("#access-denied")).ToBeHiddenAsync();
    }

    private string Url(string query) => $"{_host.BaseUrl}/{query}";

    private async Task<IPage> NewPageAsync(string timeZone = "UTC")
    {
        var page = await _host.NewPageAsync(timeZone);
        page.PageError += (_, error) => _scriptErrors.Add(error);
        _pages.Add(page);

        return page;
    }

    private async Task<IPage> OpenAsync(string query = "", string timeZone = "UTC")
    {
        var page = await NewPageAsync(timeZone);
        await page.GotoAsync(Url(query));
        await Expect(page.Locator("#filter-form")).ToBeVisibleAsync();
        await Expect(page.Locator(".log-table")).ToBeVisibleAsync();

        return page;
    }

    private async Task WaitForCallsAsync(int calls)
    {
        var watch = Stopwatch.StartNew();
        while (_host.Provider.CallCount < calls)
        {
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5), "the logs are requested");
            await Task.Delay(10);
        }
    }

    private static LogModel Log(int index, string message) => new LogModel
    {
        Level = "Information",
        Message = message,
        Timestamp = new DateTime(2026, 1, 2, 20, 15, 30, DateTimeKind.Utc)
    }.SetRowNo(0, index);
}
