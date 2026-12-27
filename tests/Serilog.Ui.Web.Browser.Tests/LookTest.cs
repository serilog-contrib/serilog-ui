using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Playwright;
using Serilog.Ui.Core.Extensions;
using Serilog.Ui.Core.Models;
using Serilog.Ui.Web.Extensions;
using Serilog.Ui.Web.Models;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace Serilog.Ui.Web.Browser.Tests;

[Trait("Ui-RazorUi", "Browser")]
public class LookTest : IClassFixture<BrowserHost>, IAsyncLifetime
{
    private static readonly string[] Levels = ["Information", "Error", "Warning", "Debug", "Verbose", "Fatal"];

    private readonly BrowserHost _host;
    private readonly List<IPage> _pages = [];
    private readonly List<string> _scriptErrors = [];

    public LookTest(BrowserHost host)
    {
        _host = host;
        _host.Provider.Logs = Levels.Select((level, index) => Log(index, $"order {index}", level)).ToList();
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
    public async Task Choosing_a_range_updates_the_url_and_list()
    {
        var page = await OpenAsync("?table=fake&startDate=2026-01-01T00:00:00Z&endDate=2026-02-01T00:00:00Z&page=2");

        await Range(page, "1h").CheckAsync();

        await Expect(page).ToHaveURLAsync(Url("?table=fake&range=1h"));
        await Expect(page.Locator("#summary")).ToContainTextAsync("logs in the last hour");
        await Expect(page.Locator("#filter-start-date")).ToBeHiddenAsync();
        _host.Provider.LastQuery!.CurrentPage.Should().Be(1);
        _host.Provider.LastQuery.EndDate.Should().BeNull();
        _host.Provider.LastQuery.StartDate!.Value.ToUniversalTime()
            .Should().BeCloseTo(DateTime.UtcNow.AddHours(-1), TimeSpan.FromMinutes(1));

        await page.ReloadAsync();
        await Expect(Range(page, "1h")).ToBeCheckedAsync();

        await Range(page, "").CheckAsync();
        await Expect(page).ToHaveURLAsync(Url("?table=fake"));
        await page.GoBackAsync();
        await Expect(Range(page, "1h")).ToBeCheckedAsync();
    }

    [Fact]
    public async Task Custom_range_shows_the_date_fields()
    {
        var page = await OpenAsync("?table=fake&range=1h");
        var start = page.Locator("#filter-start-date");
        await Expect(start).ToBeHiddenAsync();
        var calls = _host.Provider.CallCount;

        await Range(page, "custom").CheckAsync();

        await Expect(start).ToBeVisibleAsync();
        await Expect(page.Locator("#filter-end-date")).ToBeVisibleAsync();
        // there is nothing to search for yet
        await Task.Delay(1000);
        _host.Provider.CallCount.Should().Be(calls);
        await Expect(page).ToHaveURLAsync(Url("?table=fake&range=1h"));

        // the fields stay while something else changes
        await Level(page, "Error").CheckAsync();
        await Expect(page).ToHaveURLAsync(Url("?table=fake&level=Error&range=1h"));
        await Expect(page.Locator("[aria-busy]")).ToHaveCountAsync(0);
        await Expect(start).ToBeVisibleAsync();

        await start.FillAsync("2026-01-15T10:00");
        await Expect(page).ToHaveURLAsync(Url("?table=fake&level=Error&startDate=2026-01-15T10%3A00%3A00.0000000Z"));

        // and while a date is replaced
        await start.FillAsync("");
        await Expect(page).ToHaveURLAsync(Url("?table=fake&level=Error"));
        await Expect(page.Locator("[aria-busy]")).ToHaveCountAsync(0);
        await Expect(start).ToBeVisibleAsync();
        await Expect(start).ToBeFocusedAsync();
    }

    [Fact]
    public async Task A_range_drops_a_date_that_was_not_sent_yet()
    {
        var page = await OpenAsync("?table=fake");
        await Range(page, "custom").CheckAsync();
        await page.FillAsync("#filter-start-date", "2026-01-15T10:00");

        await Range(page, "7d").CheckAsync();

        await Expect(page).ToHaveURLAsync(Url("?table=fake&range=7d"));
        await Task.Delay(1000);
        await Expect(page).ToHaveURLAsync(Url("?table=fake&range=7d"));
        await Expect(page.Locator("#filter-start-date")).ToHaveValueAsync("");
    }

    [Theory]
    [InlineData("?table=fake&startDate=2026-01-01T00:00:00Z&endDate=2026-02-01T00:00:00Z")]
    [InlineData("?table=fake&range=1h&endDate=2026-02-01T00:00:00Z")]
    public async Task Old_bookmark_with_dates_selects_custom(string query)
    {
        var page = await OpenAsync(query);

        await Expect(Range(page, "custom")).ToBeCheckedAsync();
        await Expect(page.Locator("#filter-end-date")).ToHaveValueAsync("2026-02-01T00:00");
        await Expect(page).Not.ToHaveURLAsync(new Regex("range="));
    }

    [Theory]
    [InlineData("?table=fake&sortOn=Message&sortBy=Asc&level=Error", "Message:Asc")]
    [InlineData("?table=fake&sortBy=Asc&level=Error", "Timestamp:Asc")]
    public async Task Old_bookmark_with_sort_and_level_is_shown(string query, string sort)
    {
        var page = await OpenAsync(query);

        await Expect(page.Locator("#filter-sort")).ToHaveValueAsync(sort);
        await Expect(Level(page, "Error")).ToBeCheckedAsync();
    }

    [Fact]
    public async Task A_table_with_a_fixed_sort_can_only_be_sorted_by_time()
    {
        var url = await _host.StartAppAsync(options => options.RegisterDisabledSortForProviderKey("fake"));
        var page = await NewPageAsync();
        await page.GotoAsync($"{url}/?table=fake&sortOn=Level");
        await Expect(page).ToHaveURLAsync($"{url}/?table=fake");
        await Expect(page.Locator("#filter-sort")).ToHaveValueAsync("Timestamp:Desc");

        await Expect(page.Locator("#filter-sort option:disabled")).ToHaveCountAsync(4);
        await page.SelectOptionAsync("#filter-sort", "Timestamp:Asc");
        await Expect(page).ToHaveURLAsync($"{url}/?table=fake&sortBy=Asc");

        var other = await OpenAsync("?table=fake&sortOn=Level");
        await Expect(other.Locator("#filter-sort")).ToHaveValueAsync("Level:Desc");
        await Expect(other.Locator("#filter-sort option:disabled")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Clicking_a_level_badge_filters_by_it()
    {
        var page = await OpenAsync("?table=fake&page=2");

        await page.ClickAsync(".log-table button[data-level=Error]");

        await Expect(page).ToHaveURLAsync(Url("?table=fake&level=Error"));
        await Expect(Level(page, "Error")).ToBeCheckedAsync();
        await Expect(page.Locator("[aria-busy]")).ToHaveCountAsync(0);
        await Expect(page.Locator(".log-table button[data-level=Error]")).ToBeFocusedAsync();
        _host.Provider.LastQuery!.Level.Should().Be("Error");

        await page.GetByText("All levels").ClickAsync();
        await Expect(page).ToHaveURLAsync(Url("?table=fake"));
    }

    [Fact]
    public async Task Slash_focuses_search_except_while_typing()
    {
        var page = await OpenAsync("?table=fake");
        var search = page.Locator("#filter-search");

        await page.Keyboard.PressAsync("/");
        await Expect(search).ToBeFocusedAsync();
        await Expect(search).ToHaveValueAsync("");
        await page.Keyboard.PressAsync("/");
        await Expect(search).ToHaveValueAsync("/");
        await search.FillAsync("");

        await page.FocusAsync("#go-to-page");
        await page.Keyboard.PressAsync("/");
        await Expect(page.Locator("#go-to-page")).ToBeFocusedAsync();

        // nothing is typed into a radio button
        await Level(page, "").FocusAsync();
        await page.Keyboard.PressAsync("/");
        await Expect(search).ToBeFocusedAsync();
    }

    [Fact]
    public async Task Phone_hides_filters_behind_a_button_with_count()
    {
        var page = await OpenAsync("?table=fake", viewport: new() { Width = 390, Height = 844 });
        var button = page.Locator("[data-action=filters]");

        await Expect(page.Locator("#filter-search")).ToBeVisibleAsync();
        await Expect(button).ToHaveTextAsync("Filters");
        await Expect(button).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(Range(page, "1h")).ToBeHiddenAsync();
        await Expect(Level(page, "Error")).ToBeHiddenAsync();
        await Expect(page.Locator("#filter-sort")).ToBeHiddenAsync();

        await button.ClickAsync();
        await Expect(button).ToHaveAttributeAsync("aria-expanded", "true");
        await Level(page, "Error").CheckAsync();
        await Expect(button).ToHaveTextAsync("Filters · 1");
        await Range(page, "1h").CheckAsync();
        await Expect(button).ToHaveTextAsync("Filters · 2");
        await Range(page, "custom").CheckAsync();
        await Expect(page.Locator("#filter-start-date")).ToBeVisibleAsync();
        // the last hour still applies
        await Expect(button).ToHaveTextAsync("Filters · 2");

        foreach (var width in new[] { 390, 320 })
        {
            await page.SetViewportSizeAsync(width, 844);
            await ExpectNoSidewaysScrollAsync(page);
        }

        await button.ClickAsync();
        await Expect(Level(page, "Error")).ToBeHiddenAsync();
        await ExpectNoSidewaysScrollAsync(page);
    }

    [Fact]
    public async Task The_number_of_active_filters_is_what_the_url_filters_by()
    {
        var page = await OpenAsync("?table=fake", viewport: new() { Width = 390, Height = 844 });
        var button = page.Locator("[data-action=filters]");
        await button.ClickAsync();

        // no date yet: nothing is filtered by it
        await Range(page, "custom").CheckAsync();
        await Expect(button).ToHaveTextAsync("Filters");
        await Level(page, "Error").CheckAsync();
        await Expect(button).ToHaveTextAsync("Filters · 1");
        await Range(page, "").CheckAsync();
        await Expect(button).ToHaveTextAsync("Filters · 1");

        await Range(page, "custom").CheckAsync();
        await page.FillAsync("#filter-end-date", "2026-02-01T00:00");
        await Expect(button).ToHaveTextAsync("Filters · 2");
        await Range(page, "").CheckAsync();
        await Expect(button).ToHaveTextAsync("Filters · 1");
    }

    [Fact]
    public async Task Custom_without_a_date_says_which_range_applies()
    {
        var page = await OpenAsync("?table=fake&range=1h");
        var hint = page.Locator("#dates-hint");

        await Range(page, "custom").CheckAsync();
        await Expect(hint).ToHaveTextAsync("Still showing “1 hour”. Enter a date to change that.");
        await Expect(page.Locator("#filter-start-date")).ToHaveAccessibleDescriptionAsync(new Regex("1 hour"));

        // it goes on applying while something else changes
        await Level(page, "Error").CheckAsync();
        await Expect(page).ToHaveURLAsync(Url("?table=fake&level=Error&range=1h"));
        await Expect(hint).ToContainTextAsync("1 hour");

        await page.FillAsync("#filter-start-date", "2026-01-15T10:00");
        await Expect(hint).ToBeEmptyAsync();
    }

    [Fact]
    public async Task Arrow_keys_through_a_radio_group_leave_one_history_entry()
    {
        var page = await OpenAsync("?table=fake");
        var entries = await HistoryLengthAsync(page);

        await Level(page, "").FocusAsync();
        for (var step = 0; step < 3; step++) await page.Keyboard.PressAsync("ArrowDown");
        await Expect(page).ToHaveURLAsync(Url("?table=fake&level=Warning"));
        (await HistoryLengthAsync(page)).Should().Be(entries + 1);

        // another group is another change
        await Range(page, "1h").CheckAsync();
        await Expect(page).ToHaveURLAsync(Url("?table=fake&level=Warning&range=1h"));
        (await HistoryLengthAsync(page)).Should().Be(entries + 2);

        // so is the same one after a while
        await Task.Delay(1100);
        await Range(page, "24h").CheckAsync();
        await Expect(page).ToHaveURLAsync(Url("?table=fake&level=Warning&range=24h"));
        (await HistoryLengthAsync(page)).Should().Be(entries + 3);

        await page.GoBackAsync();
        await page.GoBackAsync();
        await Expect(page).ToHaveURLAsync(Url("?table=fake&level=Warning"));
        await page.GoBackAsync();
        await Expect(page).ToHaveURLAsync(Url("?table=fake"));
    }

    [Fact]
    public async Task A_slow_injected_script_holds_up_neither_the_first_paint_nor_the_theme()
    {
        var url = await _host.StartAppAsync(ui: ui => ui.InjectJavascript("/slow.js"));
        var page = await NewPageAsync();
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        var release = new TaskCompletionSource();
        await page.RouteAsync("**/slow.js", async route =>
        {
            await release.Task;
            await route.FulfillAsync(new() { ContentType = "text/javascript", Body = "window.slow = true" });
        });
        // the background of every frame
        await page.AddInitScriptAsync("""
            localStorage.setItem('serilog_ui_theme', 'dark')
            window.frames_ = []
            const record = () => {
                if (document.querySelector('header')) frames_.push(getComputedStyle(document.body).backgroundColor)
                requestAnimationFrame(record)
            }
            record()
            """);

        await page.GotoAsync($"{url}/?table=fake", new() { WaitUntil = WaitUntilState.Commit });
        await page.WaitForFunctionAsync(
            "() => performance.getEntriesByName('first-contentful-paint').length > 0", null, new() { Timeout = 5000 });

        await Expect(page.Locator("header")).ToBeVisibleAsync();
        (await page.EvaluateAsync<bool>("() => window.slow === undefined")).Should().BeTrue();
        release.SetResult();
        await Expect(page.Locator(".log-table")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-action=theme]")).ToHaveTextAsync("Theme: dark");
        var frames = await page.EvaluateAsync<string[]>("() => frames_");
        frames.Should().NotBeEmpty().And.OnlyContain(color => color == "rgb(14, 19, 26)");
    }

    [Fact]
    public async Task The_styles_do_not_mix_with_those_of_the_host()
    {
        var url = await _host.StartAppAsync(ui: ui => ui.InjectStylesheet("/host.css").InjectJavascript("/host.js"));
        var page = await NewPageAsync();
        await page.RouteAsync("**/host.css", route => route.FulfillAsync(new()
        {
            ContentType = "text/css",
            Body = ":root { --accent: lime; --line: lime; --error: lime; --ink: lime; --bg: lime }"
        }));
        await page.RouteAsync("**/host.js", route => route.FulfillAsync(new()
        {
            ContentType = "text/javascript",
            Body = "document.body.insertAdjacentHTML('beforeend', '<div id=\"host\"><button>a</button><h2>b</h2><pre>c</pre><input></div>"
                   + "<header id=\"host-header\"><button>a</button></header><main id=\"host-main\"><button>a</button></main>"
                   + "<dialog id=\"host-dialog\" open><button>a</button></dialog>')"
        }));
        await page.GotoAsync($"{url}/?table=fake");
        await Expect(page.Locator(".log-table")).ToBeVisibleAsync();

        // as the browser styles them
        (await StyleAsync("#host button", "borderTopStyle")).Should().Be("outset");
        (await StyleAsync("#host h2", "fontSize")).Should().Be("21px");
        (await StyleAsync("#host pre", "paddingTop")).Should().Be("0px");
        (await StyleAsync("#host input", "boxSizing")).Should().Be("content-box");
        foreach (var element in new[] { "header", "main", "dialog" })
        {
            (await StyleAsync($"#host-{element} button", "borderTopStyle")).Should().Be("outset", element);
            (await StyleAsync($"#host-{element}", "boxSizing")).Should().Be("content-box", element);
        }

        (await StyleAsync("#host-header", "display")).Should().Be("block");
        (await StyleAsync("#host-header", "backgroundColor")).Should().Be("rgba(0, 0, 0, 0)");
        (await StyleAsync("#host-main", "display")).Should().Be("block");
        (await page.EvaluateAsync<string>("() => getComputedStyle(document.querySelector('#host-main'), '::before').content")).Should().Be("none");
        (await StyleAsync("#host-dialog", "borderTopStyle")).Should().Be("solid");
        (await StyleAsync("#host-dialog", "borderTopLeftRadius")).Should().Be("0px");
        // and ours as we do
        (await StyleAsync(".paging a[aria-current]", "backgroundColor")).Should().Be("rgb(27, 95, 208)");
        (await StyleAsync("body", "backgroundColor")).Should().Be("rgb(233, 238, 245)");

        Task<string> StyleAsync(string selector, string property) => page.EvaluateAsync<string>(
            "([selector, property]) => getComputedStyle(document.querySelector(selector))[property]", new[] { selector, property });
    }

    [Theory]
    [InlineData(1280)]
    [InlineData(800)]
    [InlineData(320)]
    public async Task Long_values_do_not_scroll_the_page_sideways(int width)
    {
        _host.Provider.Logs = [Log(0, new string('x', 900), "Error", new string('e', 900))];
        _host.Provider.Total = 1_234_567;

        var page = await OpenAsync("?table=fake&page=61728&range=24h", viewport: new() { Width = width, Height = 800 });

        await ExpectNoSidewaysScrollAsync(page);
    }

    [Fact]
    public async Task Long_message_is_cut_to_three_lines()
    {
        _host.Provider.Logs = [Log(0, string.Join('\n', Enumerable.Range(1, 9).Select(line => $"line {line}"))), Log(1, "short")];
        var page = await OpenAsync();

        var heights = await page.Locator(".log-table .message").EvaluateAllAsync<double[]>(
            "(messages) => messages.map((message) => message.getBoundingClientRect().height)");
        heights[0].Should().BeApproximately(heights[1] * 3, 1);

        // the details have all of it
        await page.ClickAsync(".log-table tr[data-row='0'] .message");
        await Expect(page.Locator("#details")).ToContainTextAsync("line 9");
    }

    [Fact]
    public async Task Rows_from_another_day_show_the_date()
    {
        var page = await NewPageAsync("Asia/Kolkata");
        // 2026-01-03 01:30 there
        await page.Clock.SetFixedTimeAsync(new DateTime(2026, 1, 2, 20, 0, 0, DateTimeKind.Utc));
        _host.Provider.Logs =
        [
            Log(0, "today", at: new DateTime(2026, 1, 2, 19, 0, 0, DateTimeKind.Utc)),
            Log(1, "yesterday", at: new DateTime(2026, 1, 2, 18, 0, 0, DateTimeKind.Utc))
        ];

        await page.GotoAsync(Url("?table=fake"));

        await Expect(page.Locator(".log-table time")).ToHaveTextAsync(["00:30:00", "2026-01-02 23:30:00"]);
    }

    [Fact]
    public async Task Theme_follows_system_and_remembers_the_choice()
    {
        var page = await NewPageAsync();
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await page.GotoAsync(Url("?table=fake"));
        var button = page.Locator("[data-action=theme]");
        (await IsDarkAsync()).Should().BeTrue();
        (await StoredAsync()).Should().BeNull();
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        (await IsDarkAsync()).Should().BeFalse();

        await button.ClickAsync();
        (await IsDarkAsync()).Should().BeTrue();
        (await StoredAsync()).Should().Be("dark");
        await Expect(button).ToHaveTextAsync("Theme: dark");
        await page.ReloadAsync();
        await Expect(button).ToHaveTextAsync("Theme: dark");
        (await IsDarkAsync()).Should().BeTrue();

        await button.ClickAsync();
        (await IsDarkAsync()).Should().BeFalse();
        (await StoredAsync()).Should().Be("light");

        // and back to the system
        await button.ClickAsync();
        (await StoredAsync()).Should().BeNull();
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        (await IsDarkAsync()).Should().BeTrue();

        Task<string?> StoredAsync() => page.EvaluateAsync<string?>("() => localStorage.getItem('serilog_ui_theme')");

        async Task<bool> IsDarkAsync() =>
            await page.EvaluateAsync<string>("() => getComputedStyle(document.body).backgroundColor") == "rgb(14, 19, 26)";
    }

    [Theory]
    [InlineData(ColorScheme.Light, 1280)]
    [InlineData(ColorScheme.Dark, 1280)]
    [InlineData(ColorScheme.Light, 390)]
    [InlineData(ColorScheme.Dark, 390)]
    public async Task Text_contrast_is_at_least_4_5(ColorScheme scheme, int width)
    {
        _host.Provider.Logs = Levels.Append("Custom")
            .Select((level, index) => Log(index, $"order {index}", level, "OrderException: no order")).ToList();
        var page = await NewPageAsync(viewport: new() { Width = width, Height = 800 });
        await page.EmulateMediaAsync(new() { ColorScheme = scheme });
        await page.GotoAsync(Url("?table=fake&search=order&page=2&startDate=2026-01-01T00:00:00Z"));
        await Expect(page.Locator("#filter-form")).ToBeVisibleAsync();
        await Expect(page.Locator(".log-table")).ToBeVisibleAsync();
        if (width == 390) await page.ClickAsync("[data-action=filters]");

        await ExpectContrastAsync(page, 40);
    }

    [Theory]
    [InlineData(ColorScheme.Light)]
    [InlineData(ColorScheme.Dark)]
    public async Task Text_contrast_is_at_least_4_5_in_everything_else_too(ColorScheme scheme)
    {
        var basic = await _host.StartAppAsync(
            options => options.AddScopedBasicAuthFilter(), options => options.WithAuthenticationType(AuthenticationType.Basic));
        var page = await NewPageAsync();
        await page.EmulateMediaAsync(new() { ColorScheme = scheme });
        await page.GotoAsync(basic);
        await Expect(page.Locator("#login")).ToBeVisibleAsync();
        await page.FillAsync("#login-user", "a");
        await page.FillAsync("#login-password", "wrong");
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.Locator("#login [role=alert]")).Not.ToBeEmptyAsync();
        // title, warning, error, two labels, two fields, two buttons, and the page behind it
        await ExpectContrastAsync(page, 12, "#login h2", "#login .warning", "#login .login-error", "#login label", "#access-denied");

        var jwt = await _host.StartAppAsync(ui: options => options.WithAuthenticationType(AuthenticationType.Jwt));
        await page.GotoAsync(jwt);
        await page.FillAsync("#login-token", "abc");
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.Locator(".log-table")).ToBeVisibleAsync();
        await ExpectContrastAsync(page, 30, "#notifications .warning h2", "#notifications p", "#notifications button");

        var columns = await _host.StartAppAsync(options => options.RegisterColumnsInfo<ShopLog>("fake"));
        _host.Provider.Logs = Levels.Select(level => new ShopLog { Level = level, Message = "order", Tenant = "north" }).ToList();
        await page.GotoAsync($"{columns}/?table=fake");
        await Expect(page.Locator(".log-table")).ToBeVisibleAsync();
        await ExpectContrastAsync(page, 40, ".column", ".column b");

        // the details of every level, with something in every colour of the code
        _host.Provider.Logs = Levels.Append("Custom").Select((level, index) =>
        {
            var log = Log(index, "order", level, "System.Exception: no order\n   at Shop.Orders.Pay()");
            log.Properties = """{"OrderId":1,"Request":{"Path":"/","Retry":true,"Count":2}}""";
            log.PropertyType = "json";
            return log;
        }).ToList();
        await page.GotoAsync(Url("?table=fake"));
        await page.SelectOptionAsync("#live-refresh", "5");
        await page.ClickAsync("tr[data-row='0'] time");
        for (var index = 0; index <= Levels.Length; index++)
        {
            await page.ClickAsync("#details summary");
            await page.HoverAsync("[data-property=OrderId]");
            await ExpectContrastAsync(page, 60, "#live-state", "#details-title", ".details-summary time", ".details-summary p",
                "#details dt", "#details [data-action=copy-json]", "[data-property=OrderId] button",
                ".tok-exception", ".tok-method", ".tok-name", ".tok-string", ".tok-number", ".tok-keyword");
            await page.Keyboard.PressAsync("ArrowDown");
        }

        _host.Provider.Logs = [];
        _host.Provider.Total = 0;
        await page.GotoAsync(Url("?table=fake&range=1h"));
        await Expect(page.Locator(".no-logs")).ToBeVisibleAsync();
        await Range(page, "custom").CheckAsync();
        await ExpectContrastAsync(page, 20, ".no-logs h2", ".no-logs p", "#dates-hint");

        _host.Provider.Exception = new InvalidOperationException("broken");
        // the details of an error are shown in development only
        await page.GotoAsync($"{await _host.StartAppAsync(environment: "Development")}/?table=fake");
        await Expect(page.Locator("#logs .error-panel")).ToBeVisibleAsync();
        await ExpectContrastAsync(page, 20, ".error-panel h2", ".error-panel p", ".error-panel pre", ".error-panel .trace-id");
    }

    // at least so many texts, among them the ones named
    private static async Task ExpectContrastAsync(IPage page, int count, params string[] covered)
    {
        foreach (var selector in covered) await Expect(page.Locator(selector).First).ToBeVisibleAsync();

        var texts = await page.EvaluateAsync<string[]>(ContrastScript);

        texts.Should().HaveCountGreaterThanOrEqualTo(count);
        texts.Where(text => double.Parse(text.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture) < 4.5)
            .Should().BeEmpty();
    }

    // "ratio element text" for every visible text and field
    private const string ContrastScript = """
        () => {
            const canvas = document.createElement('canvas').getContext('2d', { willReadFrequently: true })
            // paints the colours over each other and reads the result
            const paint = (colors) => {
                canvas.clearRect(0, 0, 1, 1)
                for (const color of colors) { canvas.fillStyle = color; canvas.fillRect(0, 0, 1, 1) }
                return [...canvas.getImageData(0, 0, 1, 1).data].slice(0, 3)
            }
            const luminance = (rgb) => rgb
                .map((value) => value / 255)
                .map((value) => (value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4))
                .reduce((sum, value, index) => sum + value * [0.2126, 0.7152, 0.0722][index], 0)
            const backgrounds = (element) => {
                const colors = []
                for (let current = element; current; current = current.parentElement) {
                    // the band is painted behind these, not by a parent
                    if (current.matches('.levels, #summary') && innerWidth > 760 || current.matches('#summary'))
                        return [getComputedStyle(document.querySelector('header')).backgroundColor, ...colors]
                    colors.unshift(getComputedStyle(current).backgroundColor)
                }
                return colors
            }

            return [...document.body.querySelectorAll('*')]
                .filter((element) => element.checkVisibility({ visibilityProperty: true }) && !element.closest('[aria-hidden=true], .sr-only, script'))
                .filter((element) => element.matches('input:not([type=radio]), select')
                    || [...element.childNodes].some((node) => node.nodeType === Node.TEXT_NODE && node.textContent.trim()))
                .filter((element) => !element.matches('option'))
                .map((element) => {
                    const behind = backgrounds(element)
                    const [light, dark] = [paint([...behind, getComputedStyle(element).color]), paint(behind)]
                        .map(luminance).sort((a, b) => b - a)
                    return `${((light + 0.05) / (dark + 0.05)).toFixed(2)} ${element.tagName}.${element.className} ${element.textContent.trim().slice(0, 20)}`
                })
        }
        """;

    private string Url(string query) => $"{_host.BaseUrl}/{query}";

    private static ILocator Level(IPage page, string value) => page.Locator($"[name=level][value='{value}']");

    private static ILocator Range(IPage page, string value) => page.Locator($"[name=range][value='{value}']");

    private static Task<int> HistoryLengthAsync(IPage page) => page.EvaluateAsync<int>("() => history.length");

    private static async Task ExpectNoSidewaysScrollAsync(IPage page)
    {
        var wider = await page.EvaluateAsync<string[]>("""
            () => [document.documentElement, ...document.querySelectorAll('#logs, .list, .rows, .tool, #filter-form')]
                .filter((element) => element.scrollWidth > element.clientWidth && getComputedStyle(element).display !== 'contents')
                .map((element) => `${element.tagName} ${element.className} ${element.scrollWidth} > ${element.clientWidth}`)
            """);
        wider.Should().BeEmpty();
    }

    private async Task<IPage> NewPageAsync(string timeZone = "UTC", ViewportSize? viewport = null)
    {
        var page = await _host.NewPageAsync(timeZone, viewport);
        page.PageError += (_, error) => _scriptErrors.Add(error);
        _pages.Add(page);

        return page;
    }

    private async Task<IPage> OpenAsync(string query = "", ViewportSize? viewport = null)
    {
        var page = await NewPageAsync(viewport: viewport);
        await page.GotoAsync(Url(query));
        await Expect(page.Locator("#filter-form")).ToBeVisibleAsync();
        await Expect(page.Locator(".log-table")).ToBeVisibleAsync();

        return page;
    }

    private static LogModel Log(int index, string message, string level = "Information", string? exception = null, DateTime? at = null) =>
        new LogModel
        {
            Level = level,
            Message = message,
            Exception = exception,
            Timestamp = at ?? new DateTime(2026, 1, 2, 20, 15, 30, DateTimeKind.Utc)
        }.SetRowNo(0, index);

    private class ShopLog : LogModel
    {
        public string? Tenant { get; set; }
    }
}
