using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Serilog.Ui.Core.Extensions;
using Serilog.Ui.Core.Interfaces;
using Serilog.Ui.Core.Models;
using Serilog.Ui.Web.Extensions;
using Serilog.Ui.Web.Models;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace Serilog.Ui.Web.Browser.Tests;

[Trait("Ui-RazorUi", "Browser")]
public class LoginTest : IClassFixture<BrowserHost>, IAsyncLifetime
{
    private const string JwtKey = "serilog_ui_jwt_bearerToken";
    private const string UserKey = "serilog_ui_basic_user";
    // characters outside Latin-1, and a colon, which only the password may contain
    private const string User = "jörg-山";
    private const string Password = "pä:ss-€";

    private const string DeniedText = "You're not authorized to access the logs homepage!";

    private static readonly string ValidToken = Token(DateTimeOffset.UtcNow.AddHours(1));

    private readonly BrowserHost _host;
    private readonly AccessRule _access = new();
    private readonly List<IPage> _pages = [];
    private readonly List<string> _scriptErrors = [];
    private readonly ConcurrentQueue<string> _console = new();
    // the /ui/* requests, as "name authorization header"
    private readonly ConcurrentQueue<string> _requests = new();
    private string _baseUrl = null!;

    public LoginTest(BrowserHost host)
    {
        _host = host;
        _host.Provider.Logs = [Log("first message"), Log("second message")];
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
    public async Task Jwt_login_sends_bearer_and_survives_reload()
    {
        await StartJwtAsync();
        var page = await OpenAsync("?table=fake&level=Error");
        await ExpectLoginAsync(page);
        await Expect(page.GetByLabel("JWT Token")).ToBeFocusedAsync();

        await page.GetByLabel("JWT Token").FillAsync(ValidToken);
        await page.Keyboard.PressAsync("Enter");

        await ExpectLogsAsync(page);
        await Expect(page.Locator("dialog#login")).ToBeHiddenAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Authorize" })).ToBeFocusedAsync();
        await Expect(page).ToHaveURLAsync($"{_baseUrl}/?table=fake&level=Error");
        (await StoredAsync(page, JwtKey)).Should().Be(ValidToken);
        _requests.Should().HaveCount(2).And.OnlyContain(request => request.EndsWith($" Bearer {ValidToken}"));

        _requests.Clear();
        await page.ReloadAsync();

        await ExpectLogsAsync(page);
        await Expect(page.Locator("dialog#login")).ToBeHiddenAsync();
        _requests.Should().HaveCount(2).And.OnlyContain(request => request.EndsWith($" Bearer {ValidToken}"));
        await Expect(page.Locator("#notifications")).ToBeEmptyAsync();
    }

    [Fact]
    public async Task Basic_login_keeps_password_out_of_storage()
    {
        await StartBasicAsync();
        var page = await OpenAsync("?table=fake");
        await ExpectLoginAsync(page);
        await Expect(page.GetByLabel("Username")).ToHaveAttributeAsync("autocomplete", "username");
        await Expect(page.GetByLabel("Password")).ToHaveAttributeAsync("autocomplete", "current-password");
        _requests.Clear();

        await LogInAsync(page, Password);

        await ExpectLogsAsync(page);
        var expected = $"Basic {Convert.ToBase64String(Encoding.UTF8.GetBytes($"{User}:{Password}"))}";
        _requests.Should().HaveCount(2).And.OnlyContain(request => request.EndsWith($" {expected}"));
        (await StoredAsync(page, UserKey)).Should().Be(User);
        var kept = await page.EvaluateAsync<string>(
            "() => JSON.stringify([{ ...sessionStorage }, { ...localStorage }]) + location.href + document.documentElement.outerHTML");
        kept.Should().NotContain(Password).And.NotContain(expected["Basic ".Length..]);
        string.Concat(_console).Should().NotContain(Password);
        await Expect(page.Locator("#login-password")).ToHaveValueAsync("");

        _requests.Clear();
        await page.ReloadAsync();

        await ExpectLoginAsync(page);
        await Expect(page.GetByLabel("Username")).ToHaveValueAsync(User);
        await Expect(page.GetByLabel("Password")).ToHaveValueAsync("");
        await Expect(page.GetByLabel("Password")).ToBeFocusedAsync();
        _requests.Should().Equal("logs ");
    }

    [Theory]
    [InlineData(AuthenticationType.Jwt)]
    [InlineData(AuthenticationType.Basic)]
    public async Task Login_works_for_the_page_when_the_browser_allows_no_storage(AuthenticationType type)
    {
        var isJwt = type == AuthenticationType.Jwt;
        await (isJwt ? StartJwtAsync() : StartBasicAsync());
        var page = await NewPageAsync();
        // as Chromium does when the user blocks the data of a site
        await page.AddInitScriptAsync("""
            for (const name of ['sessionStorage', 'localStorage']) {
              Object.defineProperty(window, name, { get() { throw new DOMException('Access is denied', 'SecurityError') } })
            }
            """);
        await page.GotoAsync($"{_baseUrl}/");
        await ExpectLoginAsync(page);

        await LogInAsync();
        await ExpectLogsAsync(page);

        // logging out needs no storage either
        await page.GetByRole(AriaRole.Button, new() { Name = "Authorize" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Change" }).ClickAsync();
        await LogInAsync();
        await ExpectLogsAsync(page);

        await page.ReloadAsync();
        await ExpectLoginAsync(page);

        async Task LogInAsync()
        {
            if (!isJwt)
            {
                await LoginTest.LogInAsync(page, Password);
                return;
            }

            await page.GetByLabel("JWT Token").FillAsync(ValidToken);
            await page.Keyboard.PressAsync("Enter");
        }
    }

    [Fact]
    public async Task Jwt_sends_no_request_before_credentials_exist()
    {
        await StartJwtAsync();
        var page = await OpenAsync();

        await ExpectLoginAsync(page);
        await page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        // an empty form is not sent
        await Expect(page.Locator("dialog#login")).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Escape");
        await Expect(page.Locator("dialog#login")).ToBeHiddenAsync();
        await Expect(page.Locator("#access-denied")).ToBeVisibleAsync();
        await SettleAsync();
        _requests.Should().BeEmpty();

        await page.GetByRole(AriaRole.Button, new() { Name = "Authorize" }).ClickAsync();
        await ExpectLoginAsync(page);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Basic_tries_once_and_asks_after_a_403(string environment)
    {
        await StartBasicAsync(environment);
        var page = await OpenAsync();

        if (environment == "Development")
        {
            await ExpectLogsAsync(page);
            await Expect(page.Locator("dialog#login")).ToBeHiddenAsync();
            await Expect(page.Locator("#access-denied")).ToBeHiddenAsync();
            _requests.Should().Equal("logs ", "filters ");
            return;
        }

        await ExpectLoginAsync(page);
        // nobody has tried to log in yet
        await Expect(page.Locator("#login [role=alert]")).ToBeEmptyAsync();
        await SettleAsync();
        _requests.Should().Equal("logs ");
    }

    [Fact]
    public async Task Basic_loads_the_filters_when_the_first_logs_fail()
    {
        await StartBasicAsync("Development");
        _host.Provider.Exception = new InvalidOperationException("broken");

        var page = await OpenAsync();

        await Expect(page.Locator("#filter-form")).ToBeVisibleAsync();
        await Expect(page.Locator("#logs .error-panel")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_wrong_password_is_reported_and_can_be_corrected()
    {
        await StartBasicAsync();
        var page = await OpenAsync("?table=fake&level=Error");
        await ExpectLoginAsync(page);
        _requests.Clear();

        await LogInAsync(page, "wrong");

        await Expect(page.Locator("#login [role=alert]")).ToContainTextAsync("You are not logged in");
        await ExpectLoginAsync(page);
        await Expect(page.GetByLabel("Password")).ToHaveValueAsync("");
        await Expect(page.GetByLabel("Password")).ToBeFocusedAsync();
        await SettleAsync();
        _requests.Should().HaveCount(1);

        await LogInAsync(page, Password);

        await ExpectLogsAsync(page);
        await Expect(page.Locator("dialog#login")).ToBeHiddenAsync();
        await Expect(page.Locator("#access-denied")).ToBeHiddenAsync();
        await Expect(page).ToHaveURLAsync($"{_baseUrl}/?table=fake&level=Error");
    }

    [Theory]
    [InlineData("Token expired")]
    [InlineData("Token invalid")]
    public async Task Expired_or_invalid_jwt_shows_a_warning(string warning)
    {
        await StartJwtAsync();
        var token = warning == "Token expired" ? Token(DateTimeOffset.UtcNow.AddMinutes(-1)) : "not-a-token";
        var page = await OpenAsync();
        var shown = page.Locator("#notifications").GetByText(warning);

        await page.GetByLabel("JWT Token").FillAsync(token);
        await page.Keyboard.PressAsync("Enter");
        await Expect(shown).ToHaveCountAsync(1);
        await ExpectLogsAsync(page);

        await page.ReloadAsync();
        await Expect(shown).ToHaveCountAsync(1);
        await page.GetByRole(AriaRole.Button, new() { Name = "Dismiss" }).ClickAsync();
        await Expect(page.Locator("#notifications")).ToBeEmptyAsync();
    }

    [Fact]
    public async Task A_jwt_that_expires_while_the_page_is_open_warns_once()
    {
        await StartJwtAsync();
        var page = await NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync($"{_baseUrl}/");
        await page.GetByLabel("JWT Token").FillAsync(Token(DateTimeOffset.UtcNow.AddSeconds(90)));
        await page.Keyboard.PressAsync("Enter");
        await ExpectLogsAsync(page);
        await Expect(page.Locator("#notifications")).ToBeEmptyAsync();

        await page.Clock.RunForAsync(3 * 60_000);
        await Expect(page.Locator("#notifications").GetByText("Token expired")).ToHaveCountAsync(1);

        await page.GetByRole(AriaRole.Button, new() { Name = "Dismiss" }).ClickAsync();
        await page.Clock.RunForAsync(3 * 60_000);
        await Expect(page.Locator("#notifications")).ToBeEmptyAsync();
    }

    [Fact]
    public async Task Blocked_home_opens_the_app_after_login()
    {
        await StartJwtAsync(ui => ui.EnableAuthorizationOnAppRoutes(), ValidToken);
        var page = await OpenAsync("?table=fake&level=Error&page=2");
        await Expect(page.Locator("#access-denied")).ToHaveTextAsync(DeniedText);
        await ExpectLoginAsync(page);
        _requests.Should().BeEmpty();

        await page.GetByLabel("JWT Token").FillAsync(ValidToken);
        await page.Keyboard.PressAsync("Enter");

        await ExpectLogsAsync(page);
        await Expect(page.Locator("#access-denied")).ToBeHiddenAsync();
        await Expect(page).ToHaveURLAsync($"{_baseUrl}/?table=fake&level=Error&page=2");
        await Expect(page.Locator("[name=level][value='Error']")).ToBeCheckedAsync();

        // a page request carries no token: the page is blocked again, and the stored token opens it
        await page.ReloadAsync();
        await ExpectLogsAsync(page);
        await Expect(page.Locator("dialog#login")).ToBeHiddenAsync();

        // the page also handles changes and history
        await page.CheckAsync("[name=level][value=Warning]");
        await Expect(page).ToHaveURLAsync($"{_baseUrl}/?table=fake&level=Warning");
        await page.GoBackAsync();
        await Expect(page.Locator("[name=level][value='Error']")).ToBeCheckedAsync();
    }

    [Fact]
    public async Task Blocked_home_without_login_type_shows_message()
    {
        _access.Allows = _ => false;
        await StartAsync(AuthenticationType.Custom, ui => ui.EnableAuthorizationOnAppRoutes());

        var page = await OpenAsync();

        await Expect(page.Locator("#access-denied")).ToHaveTextAsync(DeniedText);
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Authorize" })).ToHaveCountAsync(0);
        await Expect(page.Locator("#login")).ToHaveCountAsync(0);
        await SettleAsync();
        _requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Cookie_or_windows_auth_loads_without_login()
    {
        await StartAsync(AuthenticationType.Custom);

        var page = await OpenAsync();

        await ExpectLogsAsync(page);
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Authorize" })).ToHaveCountAsync(0);
        _requests.Should().BeEquivalentTo("filters ", "logs ");
    }

    [Fact]
    public async Task Losing_access_clears_the_logs_and_asks_once()
    {
        await StartJwtAsync();
        var page = await OpenLoggedInAsync("?table=fake");
        _access.Allows = _ => false;
        _requests.Clear();

        // a click only: CheckAsync looks at the button again, which can be gone by then
        await page.ClickAsync("[name=level][value=Error]");

        await ExpectLoginAsync(page);
        await Expect(page.Locator("#login [role=alert]")).ToContainTextAsync("You are not logged in");
        await Expect(page.Locator(".log-table")).ToHaveCountAsync(0);
        await Expect(page.Locator("#filter-form")).ToHaveCountAsync(0);
        await Expect(page).ToHaveURLAsync($"{_baseUrl}/?table=fake&level=Error");
        await page.Keyboard.PressAsync("Escape");
        await Expect(page.Locator("dialog#login")).ToBeHiddenAsync();

        // the history changes the URL and asks for nothing
        await page.GoBackAsync();
        await SettleAsync();
        await Expect(page.Locator("dialog#login")).ToBeHiddenAsync();
        _requests.Should().HaveCount(1);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("山")]
    public async Task A_jwt_that_cannot_be_sent_is_refused_in_the_dialog(string token)
    {
        await StartJwtAsync();
        var page = await OpenAsync();
        await ExpectLoginAsync(page);

        await page.GetByLabel("JWT Token").FillAsync(token);
        await page.Keyboard.PressAsync("Enter");

        await Expect(page.Locator("#login [role=alert]")).Not.ToBeEmptyAsync();
        await ExpectLoginAsync(page);
        await Expect(page.GetByLabel("JWT Token")).ToBeFocusedAsync();
        (await StoredAsync(page, JwtKey)).Should().BeNull();
        await SettleAsync();
        _requests.Should().BeEmpty();

        await page.GetByLabel("JWT Token").FillAsync($" {ValidToken} ");
        await page.Keyboard.PressAsync("Enter");
        await ExpectLogsAsync(page);
        _requests.Should().OnlyContain(request => request.EndsWith($" Bearer {ValidToken}"));
    }

    [Fact]
    public async Task A_stored_jwt_that_cannot_be_sent_asks_for_a_new_one()
    {
        await StartJwtAsync();
        var page = await NewPageAsync();
        await page.AddInitScriptAsync($"sessionStorage.setItem('{JwtKey}', '山')");

        await page.GotoAsync($"{_baseUrl}/");

        await ExpectLoginAsync(page);
        await SettleAsync();
        _requests.Should().BeEmpty();
    }

    [Fact]
    public async Task A_403_for_the_filters_after_the_logs_loaded_ends_the_login()
    {
        await StartJwtAsync();
        var page = await NewPageAsync();
        await page.RouteAsync("**/ui/filters", route => route.FulfillAsync(new() { Status = 403 }));
        await page.GotoAsync($"{_baseUrl}/?table=fake");
        await page.GetByLabel("JWT Token").FillAsync(ValidToken);
        await page.Keyboard.PressAsync("Enter");

        await Expect(page.Locator("#login [role=alert]")).ToContainTextAsync("You are not logged in");
        await ExpectLoginAsync(page);
        await Expect(page.Locator(".log-table")).ToHaveCountAsync(0);
        await Expect(page.Locator("#summary")).ToBeEmptyAsync();
        await Expect(page.Locator("#access-denied")).ToBeVisibleAsync();
        await SettleAsync();
        _requests.Select(request => request.Split(' ')[0]).Should().Equal("logs", "filters");
    }

    [Fact]
    public async Task A_403_while_the_login_dialog_is_open_asks_in_that_dialog()
    {
        await StartJwtAsync();
        var page = await OpenLoggedInAsync("?table=fake");
        var answer = new TaskCompletionSource();
        await page.RouteAsync("**/ui/logs**", async route =>
        {
            await answer.Task;
            await route.FulfillAsync(new() { Status = 403 });
        });
        await page.RunAndWaitForRequestAsync(
            async () => await page.CheckAsync("[name=level][value=Error]"), "**/ui/logs**");
        await page.GetByRole(AriaRole.Button, new() { Name = "Authorize" }).ClickAsync();
        await Expect(page.GetByLabel("JWT Token")).ToBeDisabledAsync();

        answer.SetResult();

        await Expect(page.Locator("#login [role=alert]")).ToContainTextAsync("You are not logged in");
        await ExpectLoginAsync(page);
        await Expect(page.GetByLabel("JWT Token")).ToBeFocusedAsync();
        await Expect(page.Locator(".log-table")).ToHaveCountAsync(0);

        await page.UnrouteAsync("**/ui/logs**");
        await page.GetByLabel("JWT Token").FillAsync(ValidToken);
        await page.Keyboard.PressAsync("Enter");
        await ExpectLogsAsync(page);
    }

    [Fact]
    public async Task Losing_access_during_live_refresh_stops_it()
    {
        await StartJwtAsync();
        var page = await NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync($"{_baseUrl}/?table=fake");
        await page.GetByLabel("JWT Token").FillAsync(ValidToken);
        await page.Keyboard.PressAsync("Enter");
        await ExpectLogsAsync(page);
        await page.GetByLabel("Live refresh").SelectOptionAsync(new SelectOptionValue { Label = "5s" });
        _access.Allows = _ => false;
        _requests.Clear();

        await page.Clock.RunForAsync(5_000);

        await ExpectLoginAsync(page);
        await Expect(page.Locator(".log-table")).ToHaveCountAsync(0);
        await page.Keyboard.PressAsync("Escape");
        await page.Clock.RunForAsync(60_000);
        await Expect(page.Locator("dialog#login")).ToBeHiddenAsync();
        _requests.Should().HaveCount(1);

        // it stays off after a new login
        _access.Allows = _ => true;
        await page.GetByRole(AriaRole.Button, new() { Name = "Authorize" }).ClickAsync();
        await page.GetByLabel("JWT Token").FillAsync(ValidToken);
        await page.Keyboard.PressAsync("Enter");
        await ExpectLogsAsync(page);
        await Expect(page.GetByLabel("Live refresh")).ToHaveValueAsync("0");
        _requests.Clear();
        await page.Clock.RunForAsync(60_000);
        await SettleAsync();
        _requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Changing_the_login_turns_live_refresh_off()
    {
        await StartJwtAsync();
        var page = await OpenLoggedInAsync("?table=fake");
        await page.GetByLabel("Live refresh").SelectOptionAsync("5");

        await page.GetByRole(AriaRole.Button, new() { Name = "Authorize" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Change Token" }).ClickAsync();

        // there is nothing to refresh before the next login
        await Expect(page.Locator("#live-refresh")).ToBeDisabledAsync();
        await page.GetByLabel("JWT Token").FillAsync(ValidToken);
        await page.Keyboard.PressAsync("Enter");
        await ExpectLogsAsync(page);
        await Expect(page.GetByLabel("Live refresh")).ToBeEnabledAsync();
        await Expect(page.GetByLabel("Live refresh")).ToHaveValueAsync("0");
        await Expect(page.Locator(".live")).ToHaveAttributeAsync("data-state", "off");
    }

    [Fact]
    public async Task Change_clears_credentials_storage_and_logs()
    {
        await StartBasicAsync();
        var page = await OpenAsync("?table=fake");
        await LogInAsync(page, Password);
        await ExpectLogsAsync(page);
        _requests.Clear();

        await page.GetByRole(AriaRole.Button, new() { Name = "Authorize" }).ClickAsync();
        await Expect(page.GetByLabel("Username")).ToBeDisabledAsync();
        await Expect(page.GetByLabel("Username")).ToHaveValueAsync(User);
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Save" })).ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Button, new() { Name = "Change" }).ClickAsync();

        await Expect(page.Locator(".log-table")).ToHaveCountAsync(0);
        await Expect(page.GetByLabel("Username")).ToBeFocusedAsync();
        await Expect(page.GetByLabel("Username")).ToHaveValueAsync("");
        (await page.EvaluateAsync<int>("() => sessionStorage.length")).Should().Be(0);
        await SettleAsync();
        _requests.Should().BeEmpty();

        await LogInAsync(page, Password);
        await ExpectLogsAsync(page);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(403)]
    public async Task A_response_from_before_change_is_ignored(int status)
    {
        await StartJwtAsync();
        var page = await OpenLoggedInAsync("?table=fake");
        var answer = new TaskCompletionSource();
        var answered = new TaskCompletionSource();
        await page.RouteAsync("**/ui/logs**", async route =>
        {
            await answer.Task;
            try
            {
                await route.FulfillAsync(new()
                {
                    Status = status,
                    ContentType = "text/html",
                    Body = status == 200 ? "<section data-canonical-query=\"?table=fake\"><p id=\"old\">old</p></section>" : ""
                });
            }
            catch (PlaywrightException)
            {
                // the page has aborted the request
            }

            answered.SetResult();
        });
        await page.RunAndWaitForRequestAsync(async () => await page.CheckAsync("[name=level][value=Error]"), "**/ui/logs**");

        await page.GetByRole(AriaRole.Button, new() { Name = "Authorize" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Change Token" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
        answer.SetResult();
        await answered.Task;
        await SettleAsync();

        await Expect(page.Locator("dialog#login")).ToBeHiddenAsync();
        await Expect(page.Locator("#old")).ToHaveCountAsync(0);
        await Expect(page.Locator("#logs")).ToBeEmptyAsync();
    }

    [Fact]
    public async Task A_filters_request_from_before_a_login_does_not_block_the_new_one()
    {
        await StartJwtAsync();
        var page = await NewPageAsync();
        var hold = true;
        var held = new TaskCompletionSource();
        await page.RouteAsync("**/ui/filters", async route =>
        {
            if (!hold)
            {
                await route.ContinueAsync();
                return;
            }

            // never answered
            hold = false;
            held.SetResult();
        });
        await page.GotoAsync($"{_baseUrl}/");
        await page.GetByLabel("JWT Token").FillAsync(ValidToken);
        await page.Keyboard.PressAsync("Enter");
        await held.Task;

        await page.GetByRole(AriaRole.Button, new() { Name = "Authorize" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Change Token" }).ClickAsync();
        await page.GetByLabel("JWT Token").FillAsync(ValidToken);
        await page.Keyboard.PressAsync("Enter");

        await ExpectLogsAsync(page);
    }

    [Fact]
    public async Task Basic_login_shows_the_production_warning()
    {
        await StartBasicAsync();
        var page = await OpenAsync();

        await ExpectLoginAsync(page);

        await Expect(page.Locator("#login")).ToContainTextAsync(
            "Basic authentication should be used only for testing and development purposes.");
        await Expect(page.Locator("#login")).ToContainTextAsync(
            "Using Basic authentication is highly discouraged in production environments!");
    }

    private async Task StartAsync(AuthenticationType type, Action<UiOptions>? ui = null)
    {
        _baseUrl = await _host.StartAppAsync(
            options =>
            {
                options.Services.AddSingleton(_access);
                options.AddScopedSyncAuthFilter<AccessRuleFilter>();
            },
            options =>
            {
                options.WithAuthenticationType(type);
                ui?.Invoke(options);
            });
    }

    // accepts any bearer token unless one is given
    private Task StartJwtAsync(Action<UiOptions>? ui = null, string? token = null)
    {
        _access.Allows = header => token is null ? header.StartsWith("Bearer ") : header == $"Bearer {token}";

        return StartAsync(AuthenticationType.Jwt, ui);
    }

    // with the filter that ships with the library
    private async Task StartBasicAsync(string environment = "Production")
    {
        _baseUrl = await _host.StartAppAsync(
            options => options.AddScopedBasicAuthFilter(),
            options => options.WithAuthenticationType(AuthenticationType.Basic),
            environment,
            new() { ["SerilogUi:UserName"] = User, ["SerilogUi:Password"] = Password });
    }

    private async Task<IPage> NewPageAsync()
    {
        var page = await _host.NewPageAsync();
        page.PageError += (_, error) => _scriptErrors.Add(error);
        page.Console += (_, message) => _console.Enqueue(message.Text);
        page.Request += (_, request) =>
        {
            var name = Regex.Match(request.Url, "/ui/([a-z]+)").Groups[1].Value;
            if (name != "") _requests.Enqueue($"{name} {request.Headers.GetValueOrDefault("authorization")}");
        };
        _pages.Add(page);

        return page;
    }

    private async Task<IPage> OpenAsync(string query = "")
    {
        var page = await NewPageAsync();
        await page.GotoAsync($"{_baseUrl}/{query}");

        return page;
    }

    private async Task<IPage> OpenLoggedInAsync(string query)
    {
        var page = await OpenAsync(query);
        await page.GetByLabel("JWT Token").FillAsync(ValidToken);
        await page.Keyboard.PressAsync("Enter");
        await ExpectLogsAsync(page);

        return page;
    }

    private static async Task LogInAsync(IPage page, string password)
    {
        await page.GetByLabel("Username").FillAsync(User);
        await page.GetByLabel("Password").FillAsync(password);
        await page.Keyboard.PressAsync("Enter");
    }

    private static async Task ExpectLoginAsync(IPage page)
    {
        await Expect(page.Locator("dialog#login")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Save" })).ToBeVisibleAsync();
    }

    private static async Task ExpectLogsAsync(IPage page)
    {
        await Expect(page.Locator(".log-table tbody tr")).ToHaveCountAsync(2);
        await Expect(page.Locator("#filter-form")).ToBeVisibleAsync();
    }

    private static Task<string?> StoredAsync(IPage page, string key) =>
        page.EvaluateAsync<string?>("(key) => sessionStorage.getItem(key)", key);

    // long enough for a request that must not happen
    private static Task SettleAsync() => Task.Delay(500);

    private static string Token(DateTimeOffset expires)
    {
        return $"{Encode(new { alg = "none" })}.{Encode(new { name = "ÿ山?>", exp = expires.ToUnixTimeSeconds() })}.signature";

        static string Encode(object value) => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(value))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static LogModel Log(string message) => new()
    {
        Level = "Information",
        Message = message,
        Timestamp = new DateTime(2026, 1, 2, 20, 15, 30, DateTimeKind.Utc)
    };

    /// <summary>
    /// Decides by the Authorization header, and can change its mind while the app runs.
    /// </summary>
    private sealed class AccessRule
    {
        public Func<string, bool> Allows { get; set; } = _ => true;
    }

    private sealed class AccessRuleFilter(IHttpContextAccessor accessor, AccessRule rule) : IUiAuthorizationFilter
    {
        public bool Authorize() => rule.Allows(accessor.HttpContext!.Request.Headers.Authorization.ToString());
    }
}
