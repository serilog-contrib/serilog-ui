using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Playwright;
using Serilog.Ui.Core.Extensions;
using Serilog.Ui.Core.Models;
using Serilog.Ui.Web.Extensions;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace Serilog.Ui.Web.Browser.Tests;

/// <summary>
/// The details panel, the live refresh and the choice between local time and UTC.
/// </summary>
[Trait("Ui-RazorUi", "Browser")]
public class ViewerTest : IClassFixture<BrowserHost>, IAsyncLifetime
{
    private const string Exception = "System.TimeoutException: timed out\r\n   at Shop.Payments.Gateway.ChargeAsync()";

    private const string Properties =
        """{"OrderId":12345678901234567890,"Customer":"Jörg \"J\" <b>","Request":{"Path":"/pay","Tags":["a",1]},"Paid":false}""";

    private static readonly ViewportSize Phone = new() { Width = 390, Height = 844 };

    private readonly BrowserHost _host;
    private readonly List<IPage> _pages = [];
    private readonly List<string> _scriptErrors = [];

    public ViewerTest(BrowserHost host)
    {
        _host = host;
        _host.Provider.Logs = Enumerable.Range(0, 3).Select(index => Log(index, $"order {index}")).ToList();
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
    public async Task Details_open_from_row_and_close_with_escape()
    {
        var page = await OpenAsync();
        var button = page.GetByRole(AriaRole.Button, new() { Name = "Details of log 2" });

        await button.FocusAsync();
        await page.Keyboard.PressAsync("Enter");

        await ExpectDetailsAsync(page, 1);
        await Expect(page.GetByRole(AriaRole.Dialog, new() { Name = "Error log, 2 of 3 on this page" })).ToBeVisibleAsync();
        await Expect(page.Locator("#details-title")).ToBeFocusedAsync();
        await Expect(page.Locator("#details")).ToContainTextAsync("System.TimeoutException: timed out");
        // beside the list, which stays usable
        (await IsModalAsync(page)).Should().BeFalse();
        await page.ClickAsync("tr[data-row='2'] time");
        await ExpectDetailsAsync(page, 2);

        await page.Keyboard.PressAsync("Escape");
        await Expect(page.Locator("#details")).ToBeHiddenAsync();
        await Expect(page.Locator("tr[aria-current]")).ToHaveCountAsync(0);
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Details of log 3" })).ToBeFocusedAsync();

        await page.ClickAsync("tr[data-row='0'] .message");
        await ExpectDetailsAsync(page, 0);
        await page.Locator("#details").GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
        await Expect(page.Locator("#details")).ToBeHiddenAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Details of log 1" })).ToBeFocusedAsync();
    }

    [Fact]
    public async Task Selecting_text_in_a_row_does_not_open_its_details()
    {
        var page = await OpenAsync();

        await page.DblClickAsync("tr[data-row='1'] .message");
        await page.Keyboard.PressAsync("Escape");
        await Expect(page.Locator("#details")).ToBeHiddenAsync();

        await page.EvaluateAsync("() => getSelection().selectAllChildren(document.querySelector('.message'))");
        await page.DispatchEventAsync("tr[data-row='1'] .message", "click");
        await Expect(page.Locator("#details")).ToBeHiddenAsync();
    }

    [Fact]
    public async Task Previous_and_next_move_through_the_page()
    {
        _host.Provider.Logs = Enumerable.Range(0, 25).Select(index => Log(index, $"order {index}")).ToList();
        var page = await OpenAsync();
        var previous = page.GetByRole(AriaRole.Button, new() { Name = "Previous log" });
        var next = page.GetByRole(AriaRole.Button, new() { Name = "Next log" });
        var calls = _host.Provider.CallCount;
        await page.ClickAsync("tr[data-row='0'] time");
        await Expect(previous).ToBeDisabledAsync();

        await next.ClickAsync();
        await ExpectDetailsAsync(page, 1);
        await previous.ClickAsync();
        await ExpectDetailsAsync(page, 0);
        // the button that had the focus is disabled now, and the keys still work
        await page.Keyboard.PressAsync("ArrowUp");
        await ExpectDetailsAsync(page, 0);

        for (var index = 1; index < 25; index++) await page.Keyboard.PressAsync("ArrowDown");
        await ExpectDetailsAsync(page, 24);
        await Expect(next).ToBeDisabledAsync();
        await Expect(page.Locator("tr[aria-current]")).ToBeInViewportAsync(new() { Ratio = 1 });
        await page.Keyboard.PressAsync("ArrowDown");
        await ExpectDetailsAsync(page, 24);
        _host.Provider.CallCount.Should().Be(calls);

        // the focus goes to the log that was shown last
        await page.Keyboard.PressAsync("Escape");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Details of log 25" })).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("ArrowUp");
        await Expect(page.Locator("#details")).ToBeHiddenAsync();
    }

    [Fact]
    public async Task Arrow_keys_stay_with_the_control_that_needs_them()
    {
        var log = Log(1, "order 1");
        log.Exception = string.Join('\n', Enumerable.Range(0, 200).Select(line => $"line {line}"));
        _host.Provider.Logs = [Log(0, "order 0"), log, Log(2, "order 2")];
        var page = await OpenAsync();
        await page.ClickAsync("tr[data-row='1'] time");

        foreach (var control in new[] { "#filter-search", "#go-to-page", "#live-refresh", "#details pre >> nth=0" })
        {
            await page.Locator(control).FocusAsync();
            await page.Keyboard.PressAsync("ArrowDown");
            await ExpectDetailsAsync(page, 1);
        }

        await page.WaitForFunctionAsync("() => document.querySelector('#details pre').scrollTop > 0");

        // Escape in a text field is for the field
        await page.Locator("#filter-search").FocusAsync();
        await page.Keyboard.PressAsync("Escape");
        await ExpectDetailsAsync(page, 1);

        await page.Locator("#details [data-action=copy]").First.FocusAsync();
        await page.Keyboard.PressAsync("ArrowDown");
        await ExpectDetailsAsync(page, 2);
        // the button is gone with the log
        await Expect(page.Locator("#details-title")).ToBeFocusedAsync();

        // a code block without anything to scroll
        await page.Locator("#details pre").First.FocusAsync();
        await page.Keyboard.PressAsync("ArrowUp");
        await ExpectDetailsAsync(page, 1);
    }

    [Theory]
    [InlineData(true)]
    // plain http on another host than localhost: navigator.clipboard is missing
    [InlineData(false)]
    public async Task Copy_buttons_copy_the_full_text(bool secure)
    {
        var url = _host.BaseUrl;
        var page = await NewPageAsync();
        if (secure)
        {
            await page.Context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"]);
        }
        else
        {
            var origin = new Uri(url).GetLeftPart(UriPartial.Authority);
            url = url.Replace(origin, "http://logs.example");
            await page.RouteAsync("http://logs.example/**", async route => await route.FulfillAsync(new()
            {
                Response = await route.FetchAsync(new() { Url = route.Request.Url.Replace("http://logs.example", origin) })
            }));
        }

        await page.GotoAsync($"{url}/?table=fake");
        await Expect(page.Locator(".log-table")).ToBeVisibleAsync();
        (await page.EvaluateAsync<bool>("() => 'clipboard' in navigator && navigator.clipboard !== undefined")).Should().Be(secure);
        await page.ClickAsync("tr[data-row='1'] time");
        await ExpectDetailsAsync(page, 1);

        (await CopyAsync("Copy exception")).Should().Be(Exception.ReplaceLineEndings("\n"));
        (await CopyAsync("Copy Customer")).Should().Be("Jörg \"J\" <b>");
        (await CopyAsync("Copy Request")).ReplaceLineEndings("\n").Should()
            .Be("{\n    \"Path\": \"/pay\",\n    \"Tags\": [\n        \"a\",\n        1\n    ]\n}");
        var json = await CopyAsync("Copy as JSON");
        json.Should().Contain("\n        \"Path\"");
        JsonSerializer.Serialize(JsonDocument.Parse(json)).Should().Be(JsonSerializer.Serialize(JsonDocument.Parse(Properties)));

        // returns what a paste gives, in a text field, which has "\n" for every line break
        async Task<string> CopyAsync(string name)
        {
            // its name is "Copied" for a while
            var button = name == "Copy as JSON"
                ? page.Locator("#details [data-action=copy-json]")
                : page.Locator("#details").GetByRole(AriaRole.Button, new() { Name = name });
            var text = await button.TextContentAsync();
            await button.HoverAsync();
            await button.ClickAsync();
            await Expect(button).ToHaveTextAsync("Copied");
            await Expect(page.Locator("#copy-status")).ToHaveTextAsync("Copied");
            await Expect(button).ToBeFocusedAsync();

            await page.EvaluateAsync("() => { const field = document.createElement('textarea'); field.id = 'paste'; document.body.append(field); field.focus() }");
            await page.Keyboard.PressAsync("Control+V");
            var pasted = await page.InputValueAsync("#paste");
            await page.EvaluateAsync("() => document.getElementById('paste').remove()");

            // the button says again what it does
            await Expect(button).ToHaveTextAsync(text!);
            await Expect(page.Locator("#copy-status")).ToBeEmptyAsync();
            return pasted;
        }
    }

    [Fact]
    public async Task Copy_works_in_the_modal_details_without_a_clipboard_api()
    {
        var page = await NewPageAsync(viewport: Phone);
        await page.AddInitScriptAsync("Object.defineProperty(Navigator.prototype, 'clipboard', { value: undefined })");
        await page.GotoAsync(Url("?table=fake"));
        await page.ClickAsync("tr[data-row='1'] time");

        await page.GetByRole(AriaRole.Button, new() { Name = "Copy as JSON" }).ClickAsync();

        await Expect(page.Locator("#copy-status")).ToHaveTextAsync("Copied");
        await Expect(page.Locator("#details [data-action=copy-json]")).ToBeFocusedAsync();

        // "Copied" is not enough: everything outside of a modal dialog cannot be selected
        await page.EvaluateAsync("() => { const field = document.createElement('textarea'); field.id = 'paste'; document.getElementById('details').append(field); field.focus() }");
        await page.Keyboard.PressAsync("Control+V");
        (await page.InputValueAsync("#paste")).Should().Contain("12345678901234567890").And.Contain("\"Path\": \"/pay\"");
    }

    [Fact]
    public async Task Details_fill_the_screen_on_a_phone()
    {
        var page = await OpenAsync(viewport: Phone);

        await page.ClickAsync("tr[data-row='1'] .message");

        await ExpectDetailsAsync(page, 1);
        (await IsModalAsync(page)).Should().BeTrue();
        var box = (await page.Locator("#details").BoundingBoxAsync())!;
        (box.X, box.Y, box.Width, box.Height).Should().Be((0, 0, 390, 844));
        (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).Should().Be(390);
        for (var step = 0; step < 30; step++)
        {
            await page.Keyboard.PressAsync("Tab");
            // the browser puts the body between the last and the first control
            (await page.EvaluateAsync<bool>("() => document.activeElement === document.body || document.activeElement.closest('#details') !== null"))
                .Should().BeTrue();
        }

        // "/" is not for the page behind it
        await page.Keyboard.PressAsync("/");
        await Expect(page.Locator("#filter-search")).Not.ToBeFocusedAsync();
        await page.Keyboard.PressAsync("ArrowDown");
        await ExpectDetailsAsync(page, 2);

        // with more room, for example after a phone was turned, they are beside the list again
        await page.SetViewportSizeAsync(1280, 800);
        await page.WaitForFunctionAsync("() => !document.querySelector('#details').matches(':modal')");
        await ExpectDetailsAsync(page, 2);
        await page.SetViewportSizeAsync(390, 844);
        await page.WaitForFunctionAsync("() => document.querySelector('#details').matches(':modal')");

        await page.Keyboard.PressAsync("Escape");
        await Expect(page.Locator("#details")).ToBeHiddenAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Details of log 3" })).ToBeFocusedAsync();
    }

    [Fact]
    public async Task Closing_by_the_browser_leaves_nothing_behind()
    {
        var page = await OpenAsync(viewport: Phone);
        await page.SelectOptionAsync("#live-refresh", "900");
        await page.ClickAsync("tr[data-row='1'] .message");
        await Expect(page.Locator("#live-state")).ToHaveTextAsync("Paused");

        // what the back button of a phone does
        await page.EvaluateAsync("() => document.getElementById('details').close()");

        await Expect(page.Locator("tr[aria-current]")).ToHaveCountAsync(0);
        await Expect(page.Locator("#live-state")).ToHaveTextAsync("Live");
        await page.ClickAsync("tr[data-row='0'] .message");
        await ExpectDetailsAsync(page, 0);
    }

    [Fact]
    public async Task Hostile_log_content_does_not_run()
    {
        const string hostile = "<img src=x onerror=\"window.hacked = true\">";
        var log = Log(0, hostile, hostile, hostile);
        log.Properties = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            [hostile] = hostile,
            ["\" onfocus=\"window.hacked = true\" autofocus=\""] = "x",
            ["</template></dialog>" + hostile] = new Dictionary<string, string> { [hostile] = hostile }
        });
        var xml = Log(1, hostile, "Error", hostile);
        xml.PropertyType = "xml";
        xml.Properties = $"<properties><property key=\"&lt;img src=x onerror='window.hacked = true'&gt;\"><![CDATA[{hostile}]]></property></properties>";
        _host.Provider.Logs = [log, xml];
        var url = await _host.StartAppAsync(ui: ui => ui.WithExpandedDropdownsByDefault());
        var page = await NewPageAsync();
        await page.GotoAsync($"{url}/?table=fake");

        foreach (var index in new[] { 0, 1 })
        {
            await page.ClickAsync($"tr[data-row='{index}'] time");
            await Expect(page.Locator(".details-summary p")).ToHaveTextAsync(hostile);
            await Expect(page.Locator("#details pre").First).ToHaveTextAsync(hostile);
            await Expect(page.Locator("#details dd span").First).ToHaveTextAsync(hostile);
            await page.Locator("#details [data-action=copy]").Last.ClickAsync();
            await Expect(page.Locator("#copy-status")).Not.ToBeEmptyAsync();
        }

        (await page.EvaluateAsync<bool>("() => 'hacked' in window")).Should().BeFalse();
        await Expect(page.Locator("img")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nested_values_open_by_the_option(bool expanded)
    {
        var url = await _host.StartAppAsync(ui: ui =>
        {
            if (expanded) ui.WithExpandedDropdownsByDefault();
        });
        var page = await NewPageAsync();
        await page.GotoAsync($"{url}/?table=fake");

        await page.ClickAsync("tr[data-row='1'] time");

        await Expect(page.Locator("[data-property=Request] pre")).ToBeVisibleAsync(new() { Visible = expanded });
        await page.ClickAsync("[data-property=Request] summary");
        await Expect(page.Locator("[data-property=Request] pre")).ToBeVisibleAsync(new() { Visible = !expanded });
    }

    [Theory]
    [InlineData("filter")]
    [InlineData("page")]
    [InlineData("search")]
    [InlineData("back")]
    public async Task Another_load_of_the_logs_closes_the_details(string cause)
    {
        var page = await OpenAsync("?table=fake");
        await page.CheckAsync("[name=level][value=Warning]");
        await Expect(page).ToHaveURLAsync(Url("?table=fake&level=Warning"));
        await Expect(page.Locator("[aria-busy]")).ToHaveCountAsync(0);
        await page.ClickAsync("tr[data-row='1'] time");
        await ExpectDetailsAsync(page, 1);
        _host.Provider.Logs = [Log(0, "another log")];

        switch (cause)
        {
            case "filter":
                await page.CheckAsync("[name=level][value=Error]");
                break;
            case "page":
                await page.ClickAsync(".paging a[data-page='2']");
                break;
            case "search":
                await page.Locator("#filter-search").PressSequentiallyAsync("abc");
                // typing alone does not
                await ExpectDetailsAsync(page, 1);
                break;
            default:
                await page.GoBackAsync();
                break;
        }

        await Expect(page.Locator(".log-table .message")).ToHaveTextAsync(["another log"]);
        await Expect(page.Locator("#details")).ToBeHiddenAsync();
        if (cause == "search") await Expect(page.Locator("#filter-search")).ToBeFocusedAsync();
    }

    [Fact]
    public async Task Live_refresh_uses_the_selected_interval()
    {
        var page = await OpenWithClockAsync();
        var select = page.GetByLabel("Live refresh");
        await Expect(select).ToHaveValueAsync("0");
        await Expect(select.Locator("option")).ToHaveTextAsync(["Off", "5s", "15s", "30s", "1m", "2m", "5m", "15m"]);
        await ExpectNoCallAsync(page, 1000);

        foreach (var (label, seconds) in new[] { ("5s", 5), ("15s", 15), ("30s", 30), ("1m", 60), ("2m", 120), ("5m", 300), ("15m", 900) })
        {
            await select.SelectOptionAsync(new SelectOptionValue { Label = label });
            await Expect(page.Locator(".live")).ToHaveAttributeAsync("data-state", "on");

            foreach (var round in new[] { 1, 2 })
            {
                // the clock of the page runs on by itself as well
                await ExpectNoCallAsync(page, seconds - 2);
                await ExpectRefreshAsync(page, 2, $"{label} {round}");
            }
        }

        await select.SelectOptionAsync(new SelectOptionValue { Label = "Off" });
        await Expect(page.Locator(".live")).ToHaveAttributeAsync("data-state", "off");
        await ExpectNoCallAsync(page, 2000);

        // the choice is kept nowhere
        await select.SelectOptionAsync(new SelectOptionValue { Label = "5s" });
        await page.ReloadAsync();
        await Expect(page.Locator(".log-table")).ToBeVisibleAsync();
        await Expect(select).ToHaveValueAsync("0");
        (await page.EvaluateAsync<int>("() => localStorage.length + sessionStorage.length")).Should().Be(0);
    }

    [Fact]
    public async Task Live_refresh_waits_while_details_are_open()
    {
        var page = await OpenWithClockAsync();
        await page.SelectOptionAsync("#live-refresh", "5");
        await Expect(page.Locator("#live-state")).ToHaveTextAsync("Live");

        await page.ClickAsync("tr[data-row='1'] time");

        await Expect(page.Locator("#live-state")).ToHaveTextAsync("Paused");
        await Expect(page.Locator("#live-refresh")).ToHaveValueAsync("5");
        await ExpectNoCallAsync(page, 60);
        await ExpectDetailsAsync(page, 1);

        await page.Keyboard.PressAsync("Escape");
        await Expect(page.Locator("#live-state")).ToHaveTextAsync("Live");
        await ExpectNoCallAsync(page, 3);
        await ExpectRefreshAsync(page, 2, "resumed");
        // the focus is where closing has put it
        await Expect(page.Locator("#open-log-1")).Not.ToBeAttachedAsync();
    }

    [Fact]
    public async Task Details_opened_during_a_live_refresh_stay()
    {
        var page = await OpenWithClockAsync();
        var answer = new TaskCompletionSource();
        var answered = new TaskCompletionSource();
        await page.RouteAsync("**/ui/logs**", async route =>
        {
            await answer.Task;
            try
            {
                await route.ContinueAsync();
            }
            catch (PlaywrightException)
            {
                // the page has aborted the request
            }

            answered.SetResult();
        });
        await page.SelectOptionAsync("#live-refresh", "5");
        await page.RunAndWaitForRequestAsync(() => page.Clock.RunForAsync(5_000), "**/ui/logs**");
        // one request at a time, however long it takes
        var requests = 0;
        page.Request += (_, _) => requests++;
        await page.Clock.RunForAsync(60_000);
        requests.Should().Be(0);
        await Expect(page.Locator("[aria-busy]")).ToHaveCountAsync(0);

        await page.ClickAsync("tr[data-row='1'] time");
        _host.Provider.Logs = [Log(0, "too late")];
        answer.SetResult();
        await answered.Task;
        await Task.Delay(300);

        await ExpectDetailsAsync(page, 1);
        await Expect(page.Locator(".log-table .message")).ToHaveCountAsync(3);

        await page.UnrouteAsync("**/ui/logs**");
        await page.Keyboard.PressAsync("Escape");
        await ExpectRefreshAsync(page, 5, "resumed");
    }

    [Fact]
    public async Task Live_refresh_waits_while_the_page_is_hidden()
    {
        var page = await OpenWithClockAsync();
        await page.SelectOptionAsync("#live-refresh", "5");

        await SetHiddenAsync(true);
        await Expect(page.Locator("#live-state")).ToHaveTextAsync("Paused");
        await ExpectNoCallAsync(page, 60);

        // what is overdue is loaded at once
        _host.Provider.Logs = [Log(0, "seen again")];
        await SetHiddenAsync(false);
        await page.Clock.RunForAsync(1);
        await Expect(page.Locator(".log-table .message")).ToHaveTextAsync(["seen again"]);
        await Expect(page.Locator("#live-state")).ToHaveTextAsync("Live");

        Task SetHiddenAsync(bool hidden) => page.EvaluateAsync("""
            (hidden) => {
                Object.defineProperty(document, 'hidden', { value: hidden, configurable: true })
                document.dispatchEvent(new Event('visibilitychange'))
            }
            """, hidden);
    }

    [Fact]
    public async Task Live_refresh_does_not_add_history_entries()
    {
        var page = await OpenWithClockAsync();
        var entries = await page.EvaluateAsync<int>("() => history.length");
        await page.SelectOptionAsync("#live-refresh", "5");

        for (var round = 0; round < 3; round++) await ExpectRefreshAsync(page, 5, $"round {round}");

        (await page.EvaluateAsync<int>("() => history.length")).Should().Be(entries);
        await Expect(page).ToHaveURLAsync(Url("?table=fake"));
    }

    [Fact]
    public async Task Live_refresh_leaves_focus_scroll_and_typing_alone()
    {
        _host.Provider.Logs = Enumerable.Range(0, 50).Select(index => Log(index, $"order {index}")).ToList();
        var page = await OpenWithClockAsync();
        await page.SelectOptionAsync("#live-refresh", "5");
        // no date yet: only the form knows about it
        await page.CheckAsync("[name=range][value=custom]");

        foreach (var control in new[] { "#open-log-9", "tr[data-row='30'] button[data-level]" })
        {
            await page.Locator(control).FocusAsync();
            await page.EvaluateAsync("() => document.querySelector('.rows').scrollTo(0, 400)");
            await RefreshAsync();
            await Expect(page.Locator(control)).ToBeFocusedAsync();
            (await ScrollTopAsync(page)).Should().Be(400);
        }

        await Expect(page.Locator("[name=range][value=custom]")).ToBeCheckedAsync();

        // a page number that was not sent yet
        await page.Locator("#go-to-page").FillAsync("4");
        await RefreshAsync();
        await Expect(page.Locator("#go-to-page")).ToBeFocusedAsync();
        await Expect(page.Locator("#go-to-page")).ToHaveValueAsync("4");
        await page.Locator("#go-to-page").FillAsync("1");

        // half a word: the refresh comes before the 700 ms pause ends
        await page.Clock.RunForAsync(4_800);
        _host.Provider.Logs = [Log(0, "while typing")];
        await page.Locator("#filter-search").PressSequentiallyAsync("ab");
        await page.Clock.RunForAsync(300);
        await Expect(page.Locator(".log-table .message")).ToHaveTextAsync(["while typing"]);
        await Expect(page.Locator("#filter-search")).ToHaveValueAsync("ab");
        await Expect(page.Locator("#filter-search")).ToBeFocusedAsync();

        // the logs stay the same, their number tells that they were loaded
        async Task RefreshAsync()
        {
            _host.Provider.Total++;
            await page.Clock.RunForAsync(5_000);
            await Expect(page.Locator("#summary b")).ToHaveTextAsync($"{_host.Provider.Total}");
        }
    }

    [Theory]
    [InlineData(".open-details")]
    [InlineData("button[data-level]")]
    public async Task Live_refresh_keeps_the_focus_on_the_same_log(string control)
    {
        // the last two cannot be told apart
        var messages = new[] { "order 0", "order 1", "order 2", "order 3", "twin", "twin" };
        Show(messages);
        var page = await OpenWithClockAsync();
        await page.SelectOptionAsync("#live-refresh", "5");

        await page.Locator($"tr[data-row='3'] {control}").FocusAsync();
        await RefreshAsync(page, ["new 1", "new 0", .. messages]);
        await Expect(page.Locator($"tr[data-row='5'] {control}")).ToBeFocusedAsync();
        await Expect(page.Locator("tr:has(:focus) .message")).ToHaveTextAsync("order 3");

        await page.Locator($"tr[data-row='7'] {control}").FocusAsync();
        await RefreshAsync(page, ["new 2", "new 1", "new 0", .. messages]);
        await Expect(page.Locator($"tr[data-row='8'] {control}")).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData(".open-details")]
    [InlineData("button[data-level]")]
    public async Task Live_refresh_keeps_the_focus_in_the_list_when_the_log_is_gone(string control)
    {
        Show(Enumerable.Range(0, 50).Select(index => $"order {index}"));
        var page = await OpenWithClockAsync();
        await page.SelectOptionAsync("#live-refresh", "5");
        await page.Locator($"tr[data-row='30'] {control}").FocusAsync();
        await page.EvaluateAsync("() => document.querySelector('.rows').scrollTo(0, 400)");

        // the second time there is no row that had it
        foreach (var name in new[] { "first", "second" })
        {
            await RefreshAsync(page, Enumerable.Range(0, 50).Select(index => $"{name} {index}"));
            await Expect(page.Locator(".rows")).ToBeFocusedAsync();
            (await ScrollTopAsync(page)).Should().Be(400);
        }

        await page.Keyboard.PressAsync("Enter");
        await Expect(page.Locator("#details")).ToBeHiddenAsync();
        // reading goes on from there
        await page.Keyboard.PressAsync("Tab");
        await Expect(page.Locator(".rows :focus")).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task Live_refresh_waits_while_text_in_the_list_is_selected()
    {
        var page = await OpenWithClockAsync();
        await page.SelectOptionAsync("#live-refresh", "5");

        await SelectAsync("tr[data-row='1'] .message");
        await Expect(page.Locator("#live-state")).ToHaveTextAsync("Paused");
        await Expect(page.Locator(".live")).ToHaveAttributeAsync("data-state", "paused");
        await ExpectNoCallAsync(page, 60);
        // a longer selection is still one
        await SelectAsync(".log-table tbody");
        await ExpectNoCallAsync(page, 60);
        (await page.EvaluateAsync<string>("() => getSelection().toString()")).Should().Contain("order 1").And.Contain("order 2");

        // it goes on by itself
        await page.EvaluateAsync("() => getSelection().removeAllRanges()");
        await Expect(page.Locator("#live-state")).ToHaveTextAsync("Live");
        await ExpectRefreshAsync(page, 5, "deselected");

        // text somewhere else, up to the list, and in a text field
        await SelectAsync(".brand");
        await ExpectRefreshAsync(page, 5, "the brand is selected");
        await page.EvaluateAsync("""
            () => getSelection().setBaseAndExtent(document.querySelector('#summary'), 0, document.querySelector('.rows'), 0)
            """);
        await ExpectRefreshAsync(page, 5, "the summary is selected");
        await page.Locator("#go-to-page").SelectTextAsync();
        await ExpectRefreshAsync(page, 5, "the page number is selected");
        await Expect(page.Locator("#live-state")).ToHaveTextAsync("Live");

        // logs that the user asks for come anyway, and the selection is gone with the old ones
        await SelectAsync(".log-table .message");
        await Expect(page.Locator("#live-state")).ToHaveTextAsync("Paused");
        _host.Provider.Logs = [Log(0, "a warning")];
        await page.CheckAsync("[name=level][value=Warning]");
        await Expect(page.Locator(".log-table .message")).ToHaveTextAsync(["a warning"]);
        await Expect(page.Locator("#live-state")).ToHaveTextAsync("Live");
        await ExpectRefreshAsync(page, 5, "after the search");

        Task SelectAsync(string selector) =>
            page.EvaluateAsync("(selector) => getSelection().selectAllChildren(document.querySelector(selector))", selector);
    }

    [Fact]
    public async Task Text_selected_during_a_live_refresh_stays_selected()
    {
        var page = await OpenWithClockAsync();
        var answer = new TaskCompletionSource();
        var answered = new TaskCompletionSource();
        await page.RouteAsync("**/ui/logs**", async route =>
        {
            await answer.Task;
            try
            {
                await route.ContinueAsync();
            }
            catch (PlaywrightException)
            {
                // the page has aborted the request
            }

            answered.SetResult();
        });
        await page.SelectOptionAsync("#live-refresh", "5");
        await page.RunAndWaitForRequestAsync(() => page.Clock.RunForAsync(5_000), "**/ui/logs**");

        await page.EvaluateAsync("() => getSelection().selectAllChildren(document.querySelector('.message'))");
        await Expect(page.Locator("#live-state")).ToHaveTextAsync("Paused");
        _host.Provider.Logs = [Log(0, "too late")];
        answer.SetResult();
        await answered.Task;
        await Task.Delay(300);

        (await page.EvaluateAsync<string>("() => getSelection().toString()")).Should().Be("order 0");
        await page.UnrouteAsync("**/ui/logs**");
        await page.EvaluateAsync("() => getSelection().removeAllRanges()");
        await ExpectRefreshAsync(page, 5, "resumed");
    }

    [Fact]
    public async Task Text_selected_just_before_a_live_refresh_is_due_stays_selected()
    {
        var page = await OpenWithClockAsync();
        await page.SelectOptionAsync("#live-refresh", "5");
        // the browser reports a selection a moment later: here only when the test says so
        await page.EvaluateAsync("""
            () => {
                window.holdSelectionChange = true
                window.addEventListener('selectionchange', (event) => {
                    if (window.holdSelectionChange) event.stopImmediatePropagation()
                }, true)
            }
            """);

        await page.EvaluateAsync("() => getSelection().selectAllChildren(document.querySelector('.message'))");
        _host.Provider.Logs = [Log(0, "too late")];
        await ExpectNoCallAsync(page, 60);
        await Expect(page.Locator("#live-state")).ToHaveTextAsync("Paused");
        (await page.EvaluateAsync<string>("() => getSelection().toString()")).Should().Be("order 0");

        // the late event changes nothing, and the refresh goes on when the selection is gone
        await page.EvaluateAsync("""
            () => {
                window.holdSelectionChange = false
                document.dispatchEvent(new Event('selectionchange'))
            }
            """);
        await ExpectNoCallAsync(page, 60);
        await page.EvaluateAsync("() => getSelection().removeAllRanges()");
        await Expect(page.Locator("#live-state")).ToHaveTextAsync("Live");
        await ExpectRefreshAsync(page, 5, "resumed");
    }

    [Fact]
    public async Task Copy_as_json_keeps_every_value_of_a_repeated_name()
    {
        _host.Provider.Logs =
        [
            new DatedLog
            {
                Level = "Error", Message = "order", Paid = new DateTime(2026, 1, 1, 20, 0, 0, DateTimeKind.Utc), PropertyType = "json",
                Properties = """{"Paid":"yes","Paid (2)":1,"a":[1],"a":{"b":2},"a":null}"""
            }
        ];
        var url = await _host.StartAppAsync(options => options.RegisterColumnsInfo<DatedLog>("fake"));
        var page = await NewPageAsync();
        await page.Context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"]);
        await page.GotoAsync($"{url}/?table=fake");
        await page.ClickAsync("tr[data-row='0'] .message");

        await page.ClickAsync("#details [data-action=copy-json]");
        await Expect(page.Locator("#details [data-action=copy-json]")).ToHaveTextAsync("Copied");

        var json = JsonDocument.Parse(await page.EvaluateAsync<string>("() => navigator.clipboard.readText()"));
        json.RootElement.EnumerateObject().Select(property => (property.Name, JsonSerializer.Serialize(property.Value))).Should().Equal(
            ("Paid", "\"2026-01-01T20:00:00.0000000Z\""),
            ("Paid (2)", "\"yes\""),
            ("Paid (2) (2)", "1"),
            ("a", "[1]"),
            ("a (2)", "{\"b\":2}"),
            ("a (3)", "null"));
    }

    [Fact]
    public async Task A_date_is_copied_with_its_full_value()
    {
        _host.Provider.Logs = [new DatedLog { Level = "Error", Message = "order", Paid = new DateTime(2026, 1, 1, 20, 0, 0, 204, DateTimeKind.Utc) }];
        var url = await _host.StartAppAsync(options => options.RegisterColumnsInfo<DatedLog>("fake"));
        var page = await NewPageAsync("Asia/Kolkata");
        await page.Context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"]);
        await page.GotoAsync($"{url}/?table=fake");
        await page.ClickAsync("tr[data-row='0'] .message");
        await page.HoverAsync("[data-property=Paid]");

        await page.ClickAsync("[data-property=Paid] [data-action=copy]");
        await Expect(page.Locator("#copy-status")).ToHaveTextAsync("Copied");
        (await page.EvaluateAsync<string>("() => navigator.clipboard.readText()")).Should().Be("2026-01-01T20:00:00.2040000Z");

        await page.ClickAsync("#details [data-action=copy-json]");
        await Expect(page.Locator("#details [data-action=copy-json]")).ToHaveTextAsync("Copied");
        (await page.EvaluateAsync<string>("() => navigator.clipboard.readText()")).Should().Contain("\"Paid\": \"2026-01-01T20:00:00.2040000Z\"");
    }

    [Fact]
    public async Task Live_refresh_goes_on_after_an_error_and_stops_after_a_403()
    {
        var page = await OpenWithClockAsync();
        await page.SelectOptionAsync("#live-refresh", "5");

        _host.Provider.Exception = new InvalidOperationException("broken");
        await page.Clock.RunForAsync(5_000);
        await Expect(page.Locator("#logs .error-panel")).ToBeVisibleAsync();
        _host.Provider.Exception = null;
        await ExpectRefreshAsync(page, 5, "works again");

        await page.RouteAsync("**/ui/logs**", route => route.FulfillAsync(new() { Status = 403 }));
        await page.Clock.RunForAsync(5_000);
        await Expect(page.Locator("#access-denied")).ToBeVisibleAsync();
        await Expect(page.Locator("#live-refresh")).ToHaveValueAsync("0");
        await Expect(page.Locator(".live")).ToHaveAttributeAsync("data-state", "off");
        await page.UnrouteAsync("**/ui/logs**");
        await ExpectNoCallAsync(page, 60);
    }

    [Fact]
    public async Task Local_utc_switch_changes_times_without_a_request()
    {
        var log = new DatedLog
        {
            Level = "Error",
            Message = "order",
            Timestamp = new DateTime(2026, 1, 2, 4, 30, 0, 204, DateTimeKind.Utc),
            Paid = new DateTime(2026, 1, 1, 20, 0, 0, DateTimeKind.Utc)
        };
        _host.Provider.Logs = [log];
        var url = await _host.StartAppAsync(options => options.RegisterColumnsInfo<DatedLog>("fake"));
        var page = await NewPageAsync("Asia/Kolkata");
        await page.Clock.SetFixedTimeAsync(new DateTime(2026, 1, 2, 5, 0, 0, DateTimeKind.Utc));
        await page.GotoAsync($"{url}/?table=fake&startDate=2026-01-01T00:00:00Z");
        var time = page.Locator(".log-table .time time");
        await Expect(time).ToHaveTextAsync("10:00:00");
        await page.ClickAsync("tr[data-row='0'] .message");
        await Expect(page.Locator(".details-summary time")).ToHaveTextAsync("2026-01-02 10:00:00.204");
        var address = page.Url;
        var calls = _host.Provider.CallCount;
        var button = page.GetByRole(AriaRole.Button, new() { Name = "Time: local" });

        await button.ClickAsync();

        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Time: UTC" })).ToBeVisibleAsync();
        await Expect(time).ToHaveTextAsync("04:30:00 UTC");
        await Expect(page.Locator(".column time")).ToHaveTextAsync("2026-01-01 20:00:00 UTC");
        await Expect(page.Locator(".details-summary time")).ToHaveTextAsync("2026-01-02 04:30:00.204 UTC");
        await Expect(page.Locator("[data-property=Paid] time")).ToHaveTextAsync("2026-01-01 20:00:00 UTC");
        // the date fields go on meaning local time, and say so
        await Expect(page.Locator("#filter-start-date")).ToHaveValueAsync("2026-01-01T05:30");
        await Expect(page.Locator("#dates-hint")).ToContainTextAsync("local time");
        _host.Provider.CallCount.Should().Be(calls);
        page.Url.Should().Be(address);
        await ExpectDetailsAsync(page, 0);

        // the next logs are in UTC too, and nothing is remembered, as in the React app
        await page.ClickAsync("#filter-form [type=submit]");
        await Expect(page.Locator("#details")).ToBeHiddenAsync();
        await Expect(time).ToHaveTextAsync("04:30:00 UTC");
        await page.ReloadAsync();
        await Expect(time).ToHaveTextAsync("10:00:00");
        await button.ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Time: UTC" }).ClickAsync();
        await Expect(time).ToHaveTextAsync("10:00:00");
        await Expect(page.Locator("#dates-hint")).ToBeEmptyAsync();
    }

    [Fact]
    public async Task A_day_is_the_one_of_the_chosen_time_zone()
    {
        // 2026-01-03 01:30 in India, still 2026-01-02 in UTC
        _host.Provider.Logs = [Log(0, "order", at: new DateTime(2026, 1, 2, 18, 0, 0, DateTimeKind.Utc))];
        var page = await NewPageAsync("Asia/Kolkata");
        await page.Clock.SetFixedTimeAsync(new DateTime(2026, 1, 2, 20, 0, 0, DateTimeKind.Utc));
        await page.GotoAsync(Url("?table=fake"));
        await Expect(page.Locator(".log-table time")).ToHaveTextAsync("2026-01-02 23:30:00");

        await page.ClickAsync("[data-action=time-zone]");

        await Expect(page.Locator(".log-table time")).ToHaveTextAsync("18:00:00 UTC");
        await Expect(page.Locator(".with-dates")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Keyboard_reaches_every_control_with_a_name()
    {
        var page = await OpenAsync("?table=fake&startDate=2026-01-01T00:00:00Z");
        await page.ClickAsync("tr[data-row='1'] time");
        await page.ClickAsync("[data-property=Request] summary");
        await page.EvaluateAsync("() => { document.activeElement.blur(); getSelection().removeAllRanges(); scrollTo(0, 0) }");

        // one radio button of a group is reached with Tab, the others with the arrow keys
        var expected = await page.EvaluateAsync<string[]>("""
            () => {
                window.key = (element) => element.type === 'radio' ? `radio ${element.name}`
                    : `${element.tagName} ${element.id} ${element.dataset.action ?? ''} ${element.ariaLabel ?? ''} ${element.textContent.trim().slice(0, 30)}`
                return [...document.querySelectorAll('a[href], button:enabled, input:enabled, select:enabled, summary, pre')]
                    .filter((element) => element.checkVisibility()).map(key)
            }
            """);
        var reached = new HashSet<string>();
        var unnamed = new HashSet<string>();
        for (var step = 0; step < 100; step++)
        {
            await page.Keyboard.PressAsync("Tab");
            var focused = await page.EvaluateAsync<string[]>("""
                () => {
                    const element = document.activeElement
                    const labels = [...(element.labels ?? [])].map((label) => label.textContent).join('')
                    const text = element.matches('select, input') ? '' : element.textContent
                    return [key(element), (element.ariaLabel ?? '') + labels + text]
                }
                """);
            reached.Add(focused[0]);
            if (focused[1].Trim().Length == 0) unnamed.Add(focused[0]);
        }

        expected.Should().Contain(key => key.Contains("live-refresh")).And.Contain(key => key.Contains("time-zone"))
            .And.Contain(key => key.Contains("Copy OrderId")).And.Contain(key => key.Contains("Next log"));
        expected.Distinct().Except(reached).Should().BeEmpty();
        unnamed.Should().BeEmpty();
    }

    private string Url(string query) => $"{_host.BaseUrl}/{query}";

    // the panel and the marked row show the same log
    private static async Task ExpectDetailsAsync(IPage page, int index)
    {
        await Expect(page.Locator("#details")).ToBeVisibleAsync();
        await Expect(page.Locator("tr[aria-current=true]")).ToHaveAttributeAsync("data-row", $"{index}");
        var message = await page.Locator("tr[aria-current=true] .message").TextContentAsync();
        await Expect(page.Locator(".details-summary p")).ToHaveTextAsync(message!);
    }

    private static Task<bool> IsModalAsync(IPage page) =>
        page.EvaluateAsync<bool>("() => document.querySelector('#details').matches(':modal')");

    private static Task<int> ScrollTopAsync(IPage page) => page.EvaluateAsync<int>("() => document.querySelector('.rows').scrollTop");

    private void Show(IEnumerable<string> messages) =>
        _host.Provider.Logs = messages.Select((message, index) => Log(index, message)).ToList();

    // loads the logs with the next live refresh; the first one has to be another one than before
    private async Task RefreshAsync(IPage page, IEnumerable<string> messages)
    {
        Show(messages);
        await page.Clock.RunForAsync(5_000);
        await Expect(page.Locator(".log-table .message").First).ToHaveTextAsync(messages.First());
    }

    // moves the clock of the page and waits for the logs that a live refresh brings
    private async Task ExpectRefreshAsync(IPage page, int seconds, string message)
    {
        var calls = _host.Provider.CallCount;
        _host.Provider.Logs = [Log(0, message)];
        await page.Clock.RunForAsync(seconds * 1000);
        await Expect(page.Locator(".log-table .message")).ToHaveTextAsync([message]);
        _host.Provider.CallCount.Should().Be(calls + 1);
    }

    private async Task ExpectNoCallAsync(IPage page, int seconds)
    {
        var calls = _host.Provider.CallCount;
        await page.Clock.RunForAsync(seconds * 1000);
        // long enough for a request that must not happen
        await Task.Delay(100);
        _host.Provider.CallCount.Should().Be(calls);
    }

    private async Task<IPage> NewPageAsync(string timeZone = "UTC", ViewportSize? viewport = null)
    {
        var page = await _host.NewPageAsync(timeZone, viewport);
        page.PageError += (_, error) => _scriptErrors.Add(error);
        _pages.Add(page);

        return page;
    }

    private async Task<IPage> OpenAsync(string query = "?table=fake", ViewportSize? viewport = null)
    {
        var page = await NewPageAsync(viewport: viewport);
        await page.GotoAsync(Url(query));
        await Expect(page.Locator("#filter-form")).ToBeVisibleAsync();
        await Expect(page.Locator(".log-table")).ToBeVisibleAsync();

        return page;
    }

    private async Task<IPage> OpenWithClockAsync()
    {
        var page = await NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync(Url("?table=fake"));
        await Expect(page.Locator("#filter-form")).ToBeVisibleAsync();
        await Expect(page.Locator(".log-table")).ToBeVisibleAsync();

        return page;
    }

    private static LogModel Log(
        int index, string message, string level = "Error", string? exception = Exception, DateTime? at = null) =>
        new LogModel
        {
            Level = level,
            Message = message,
            Exception = exception,
            Timestamp = at ?? new DateTime(2026, 1, 2, 20, 15, 30, DateTimeKind.Utc),
            Properties = Properties,
            PropertyType = "json"
        }.SetRowNo(0, index);

    private class DatedLog : LogModel
    {
        public DateTime Paid { get; set; }
    }
}
