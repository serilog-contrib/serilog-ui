using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Serilog.Ui.Core;
using Serilog.Ui.Core.Attributes;
using Serilog.Ui.Core.Extensions;
using Serilog.Ui.Core.Interfaces;
using Serilog.Ui.Core.Models;
using Serilog.Ui.Core.Models.Options;
using Serilog.Ui.Web.Endpoints;
using Serilog.Ui.Web.Extensions;
using Serilog.Ui.Web.Models;
using Serilog.Ui.Web.Tests.Utilities.Authorization;
using Xunit;

namespace Serilog.Ui.Web.Tests.RazorUi;

[Trait("Ui-RazorUi", "Web")]
public class FragmentsTest
{
    private const string Hostile = "<script>alert(1)</script>";

    private static FakeDataProvider WithLogs(params LogModel[] logs) => new() { Logs = logs, Total = logs.Length };

    private static LogModel Log(string message = "hello") => new LogModel
    {
        Level = "Information",
        Message = message,
        Timestamp = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
        Exception = "{\"error\":\"boom\"}",
        Properties = "{\"a\":1,\"b\":{\"c\":2}}",
        PropertyType = "json"
    }.SetRowNo(0, 0);

    private static async Task<(HttpResponseMessage Response, string Body)> GetAsync(RazorUiFactory factory, string url)
    {
        var response = await factory.CreateClient().GetAsync($"/serilog-ui/{url}");

        return (response, await response.Content.ReadAsStringAsync());
    }

    private static Action<Core.Interfaces.ISerilogUiOptionsBuilder> Capture(CapturingLoggerProvider logs) =>
        options => options.Services.AddSingleton<ILoggerProvider>(logs);

    [Theory]
    [InlineData("ui/filters", "sync")]
    [InlineData("ui/filters", "async")]
    [InlineData("ui/filters", "basic")]
    [InlineData("ui/logs", "sync")]
    [InlineData("ui/logs", "async")]
    [InlineData("ui/logs", "basic")]
    public async Task Fragments_return_403_and_empty_body_when_a_filter_denies(string path, string filter)
    {
        await using var factory = new RazorUiFactory(services =>
        {
            _ = filter switch
            {
                "sync" => services.AddScopedSyncAuthFilter<ForbidLocalRequestFilter>(),
                "async" => services.AddScopedAsyncAuthFilter<ForbidLocalRequestAsyncFilter>(),
                _ => services.AddScopedBasicAuthFilter()
            };
        }) { Provider = WithLogs(Log()) };

        var (response, body) = await GetAsync(factory, path);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        body.Should().BeEmpty();
        factory.Provider.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task Filters_list_every_provider_key()
    {
        await using var factory = new RazorUiFactory(services =>
        {
            services.Services.AddSingleton<IDataProvider>(new FakeDataProvider("other"));
            services.Services.AddSingleton<IDataProvider>(new FakeDataProvider("\"><b>x"));
        });

        var (response, body) = await GetAsync(factory, "ui/filters");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        body.Should()
            .Contain("<form id=\"filter-form\"")
            .And.Contain("value=\"fake\"")
            .And.Contain("value=\"other\"")
            .And.NotContain("<b>x")
            .And.Contain("name=\"table\"")
            .And.Contain("name=\"level\"")
            .And.MatchRegex("type=\"datetime-local\"[^>]*name=\"startDate\"[^>]*step=\"1\"")
            .And.MatchRegex("type=\"datetime-local\"[^>]*name=\"endDate\"[^>]*step=\"1\"")
            .And.Contain("name=\"search\"")
            .And.Contain("name=\"sort\"")
            .And.Contain("data-action=\"filters\"")
            .And.Contain("data-action=\"reset\"");
        AssertLabelled(body);
        Values("level").Should().Equal("", "Fatal", "Error", "Warning", "Information", "Debug", "Verbose");
        Values("range").Should().Equal("", "15m", "1h", "24h", "7d", "custom");
        factory.Provider.CallCount.Should().Be(0);

        string[] Values(string name) => Regex.Matches(body, $"<input[^>]*type=\"radio\"[^>]*name=\"{name}\"[^>]*\\svalue(?:=\"([^\"]*)\")?")
            .Select(m => m.Groups[1].Value).ToArray();
    }

    [Fact]
    public async Task Logs_render_rows_and_canonical_query()
    {
        await using var factory = new RazorUiFactory { Provider = WithLogs(Log()) };

        var (response, body) = await GetAsync(factory, "ui/logs?table=nope&page=x");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        body.Should()
            .Contain("data-canonical-query=\"?table=fake\"")
            .And.Contain("<table")
            .And.Contain("<th scope=\"col\"")
            .And.Contain("hello")
            .And.MatchRegex("<tr[^>]* data-row=\"0\"")
            .And.MatchRegex("<button[^>]* data-level=\"Information\"[^>]*>Information</button>")
            .And.Contain("<time datetime=\"2026-01-02T03:04:05.0000000Z\" data-format=\"short\">2026-01-02 03:04:05</time>")
            .And.Contain("name=\"entriesPerPage\"")
            .And.Contain("name=\"page\"")
            .And.Contain("data-action=\"copy\"")
            .And.NotContain("style=")
            .And.NotMatchRegex("\\son[a-z]+=")
            .And.NotContain("<script");
        AssertLabelled(body);

        body.Should()
            .MatchRegex("<button[^>]* id=\"open-log-0\"[^>]* aria-label=\"Details of log 1\"")
            .And.Contain("<template data-details=\"0\" data-level=\"Information\">")
            .And.NotContain("<dialog")
            .And.MatchRegex("<div data-property=\"a\" data-copy-block>\\s*<dt>a</dt>\\s*<dd data-json>\\s*<span data-copy-source>1</span>")
            .And.MatchRegex("<div data-property=\"b\"[^>]*>\\s*<dt>b</dt>\\s*<dd data-json>\\s*<details>\\s*<summary>{&quot;c&quot;:2}</summary>\\s*<pre");
    }

    [Fact]
    public async Task Logs_ids_are_unique_over_rows()
    {
        await using var factory = new RazorUiFactory { Provider = WithLogs(Log(), Log(), Log()) };

        var (_, body) = await GetAsync(factory, "ui/logs");

        Regex.Matches(body, "\\sid=\"([^\"]*)\"").Select(m => m.Groups[1].Value)
            .Should().OnlyHaveUniqueItems().And.OnlyContain(id => Regex.IsMatch(id, "^[a-zA-Z][a-zA-Z0-9-]*$"));
    }

    [Fact]
    public async Task Logs_page_links_keep_the_query()
    {
        var provider = WithLogs(Log());
        provider.Total = 100;
        await using var factory = new RazorUiFactory { Provider = provider };

        var (_, body) = await GetAsync(factory, "ui/logs?level=Error&page=2");

        body.Should()
            .Contain("data-page=\"1\" href=\"/serilog-ui/?table=fake&amp;level=Error\"")
            .And.Contain("data-page=\"3\" href=\"/serilog-ui/?table=fake&amp;level=Error&amp;page=3\"")
            .And.Contain("data-page=\"10\"")
            .And.NotContain("data-page=\"11\"")
            .And.Contain("aria-current=\"page\"");
    }

    [Fact]
    public async Task Logs_pass_the_query_to_the_provider()
    {
        await using var factory = new RazorUiFactory();

        await GetAsync(factory, "ui/logs?page=2&entriesPerPage=25&level=Error");

        var query = factory.Provider.LastQuery!;
        query.Page.Should().Be(1);
        query.Count.Should().Be(25);
        query.Level.Should().Be("Error");
    }

    [Fact]
    public async Task Logs_switch_to_the_table_of_the_query()
    {
        var other = new FakeDataProvider("other");
        await using var factory = new RazorUiFactory(services => services.Services.AddSingleton<IDataProvider>(other));

        await GetAsync(factory, "ui/logs?table=other");

        other.CallCount.Should().Be(1);
        factory.Provider.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task Logs_encode_message_level_and_properties()
    {
        var log = new LogModel
        {
            Level = Hostile,
            Message = Hostile,
            Exception = Hostile,
            Properties = $"{{\"{Hostile}\":\"{Hostile}\",\"\\\" onclick=\\\"x\":{{\"{Hostile}\":\"{Hostile}\"}}}}",
            PropertyType = "json"
        };
        await using var factory = new RazorUiFactory { Provider = WithLogs(log) };

        var (response, body) = await GetAsync(factory, $"ui/logs?search={Uri.EscapeDataString(Hostile)}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        body.Should().Contain("alert(1)").And.NotContain("<script").And.NotContain("\" onclick");
    }

    [Theory]
    [InlineData("ui/logs?startDate=2026-02-01T00:00:00Z&endDate=2026-01-01T00:00:00Z")]
    public async Task Logs_with_start_after_end_return_400(string url)
    {
        await using var factory = new RazorUiFactory();

        var (response, body) = await GetAsync(factory, url);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        body.Should().Contain("Start date cannot be greater than end date");
        factory.Provider.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task Logs_empty_result_says_no_logs_found()
    {
        await using var factory = new RazorUiFactory();

        var (response, body) = await GetAsync(factory, "ui/logs");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        body.Should().Contain("No logs found").And.Contain("data-canonical-query=\"?table=fake\"");
    }

    [Theory]
    [InlineData("Development", false, true)]
    [InlineData("Development", true, false)]
    // a proxy on the same machine that sends no X-Forwarded-For makes every request look local
    [InlineData("Production", false, false)]
    [InlineData("Production", true, false)]
    public async Task Logs_provider_failure_returns_500(string environment, bool remote, bool hasDetails)
    {
        var logs = new CapturingLoggerProvider();
        var failure = new InvalidOperationException("database is down");
        // the test program drops the host arguments, so UseEnvironment would not reach the app
        var hostEnvironment = Substitute.For<IHostEnvironment>();
        hostEnvironment.EnvironmentName.Returns(environment);
        await using var factory = new RazorUiFactory(services =>
        {
            Capture(logs)(services);
            services.Services.AddSingleton(hostEnvironment);
        }) { Provider = new FakeDataProvider { Exception = failure } };
        var client = factory.CreateClient();
        if (remote) client.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.7");

        var response = await client.GetAsync("/serilog-ui/ui/logs");
        var body = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        body.Should().Contain("role=\"alert\"");
        body.Contains("database is down").Should().Be(hasDetails);
        body.Contains(nameof(InvalidOperationException)).Should().Be(hasDetails);
        logs.FragmentErrors.Should().Equal(failure);
    }

    [Fact]
    public async Task Logs_provider_timeout_is_a_500()
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new RazorUiFactory(Capture(logs))
        {
            Provider = new FakeDataProvider { Exception = new TaskCanceledException("timeout") }
        };

        var (response, _) = await GetAsync(factory, "ui/logs");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        logs.FragmentErrors.Should().HaveCount(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Logs_client_abort_is_not_logged_as_error(bool providerHonoursToken)
    {
        using var aborted = new CancellationTokenSource();
        var provider = new FakeDataProvider
        {
            Delay = providerHonoursToken ? TimeSpan.FromMinutes(1) : TimeSpan.Zero,
            // a provider may answer, or fail in its own way, after the client has left
            Exception = providerHonoursToken ? null : new InvalidOperationException("connection closed")
        };
        var logs = new CapturingLoggerProvider();
        await using var factory = new RazorUiFactory();
        using var scope = factory.Services.CreateScope();
        var (fragments, context) = Direct(scope.ServiceProvider, logs, provider);
        context.RequestAborted = aborted.Token;
        if (providerHonoursToken) aborted.CancelAfter(50);
        else await aborted.CancelAsync();

        await fragments.GetLogsAsync();

        logs.FragmentErrors.Should().BeEmpty();
        context.Response.StatusCode.Should().Be(200);
        context.Response.Body.Length.Should().Be(0);
    }

    [Fact]
    public async Task Logs_without_a_provider_say_no_logs_found()
    {
        await using var factory = new RazorUiFactory();
        using var scope = factory.Services.CreateScope();
        var (fragments, context) = Direct(scope.ServiceProvider, new CapturingLoggerProvider());

        await fragments.GetLogsAsync();

        context.Response.StatusCode.Should().Be(200);
        context.Response.Body.Position = 0;
        (await new StreamReader(context.Response.Body).ReadToEndAsync()).Should().Contain("No logs found");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Expanded_dropdowns_render_open(bool expanded)
    {
        await using var factory = new RazorUiFactory(ui: ui =>
        {
            if (expanded) ui.WithExpandedDropdownsByDefault();
        }) { Provider = WithLogs(Log()) };

        var (_, body) = await GetAsync(factory, "ui/logs");

        body.Should().Contain("<details");
        body.Contains("<details open").Should().Be(expanded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Logs_say_when_the_table_cannot_sort(bool disabled)
    {
        await using var factory = new RazorUiFactory(services =>
        {
            if (disabled) services.RegisterDisabledSortForProviderKey("fake");
        });

        var (_, body) = await GetAsync(factory, "ui/logs");

        body.Contains(" data-fixed-sort").Should().Be(disabled);
    }

    [Fact]
    public async Task Logs_mark_search_matches_without_raw_html()
    {
        await using var factory = new RazorUiFactory { Provider = WithLogs(Log("say <b>hi</b>\n <B>again")) };

        var (_, body) = await GetAsync(factory, "ui/logs?search=%3Cb%3E");

        body.Should()
            .Contain("<div class=\"message\">say <mark>&lt;b&gt;</mark>hi&lt;/b&gt;&#xA; <mark>&lt;B&gt;</mark>again</div>")
            .And.NotContain("<b>hi");
    }

    [Theory]
    // the response was many times larger than the logs, and took gigabytes of memory to render
    [InlineData("objects", 100, 50_000, "", 20)]
    [InlineData("numbers", 10, 190_000, "", 4)]
    [InlineData("rows", 100, 10_000, "", 10)]
    [InlineData("message", 100, 20_000, "?search=a", 5)]
    public async Task A_page_of_large_logs_has_a_limited_size(string shape, int count, int length, string search, int megabytes)
    {
        var item = shape == "objects" ? "{\"id\":123,\"name\":\"widget one\",\"price\":9.99,\"ok\":true}" : "1";
        var log = shape switch
        {
            "message" => new LogModel { Message = new string('a', length) },
            "rows" => new LogModel { PropertyType = "json", Properties = $"{{{string.Join(',', Enumerable.Range(0, length / 11).Select(i => $"\"p{i}\":{i}"))}}}" },
            _ => new LogModel { PropertyType = "json", Properties = $"{{\"Body\":[{string.Join(',', Enumerable.Repeat(item, length / (item.Length + 1)))}]}}" }
        };
        await using var factory = new RazorUiFactory { Provider = WithLogs(Enumerable.Repeat(log, count).ToArray()) };

        var (response, body) = await GetAsync(factory, $"ui/logs{search}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        Regex.Matches(body, "<tr[^>]* data-row=").Should().HaveCount(count);
        body.Length.Should().BeLessThan(megabytes * 1_000_000);
    }

    [Fact]
    public async Task Logs_show_the_first_exception_line()
    {
        var log = Log();
        log.Exception = "System.TimeoutException: timed out\n   at Shop.Pay()";
        await using var factory = new RazorUiFactory { Provider = WithLogs(log) };

        var (_, body) = await GetAsync(factory, "ui/logs?search=timed");

        body.Should().Contain("<div class=\"exception-line\">System.TimeoutException: <mark>timed</mark> out</div>")
            .And.NotContain("exception-summary");
    }

    [Fact]
    public async Task Details_say_what_an_exception_in_json_is_about()
    {
        var log = Log();
        log.Exception = "{\"_t\":\"IOException\",\"HResult\":1,\"Message\":\"no <disk>\"}";
        await using var factory = new RazorUiFactory { Provider = WithLogs(log) };

        var (_, body) = await GetAsync(factory, "ui/logs");

        body.Should()
            .Contain("<div class=\"exception-line\">IOException: no &lt;disk&gt;</div>")
            .And.MatchRegex("<p class=\"exception-summary\">IOException: no &lt;disk&gt;</p>\\s*<pre data-copy-source[^>]*aria-label=\"Exception\"");
    }

    [Fact]
    public async Task Logs_show_additional_columns_and_leave_out_removed_ones()
    {
        var log = new CustomLog { Message = "hello", Exception = "boom", Tenant = "north <1>", Payload = "{\"a\":1}" };
        await using var factory = new RazorUiFactory(services => services.RegisterColumnsInfo<CustomLog>("fake"))
        {
            Provider = WithLogs(log)
        };

        var (_, body) = await GetAsync(factory, "ui/logs");

        body.Should()
            .Contain("<span class=\"column\"><b>Tenant</b> north &lt;1&gt;</span>")
            // code does not fit a line: it is in the details only
            .And.NotContain("<b>Payload</b>")
            .And.Contain("<dt>Payload</dt>")
            .And.NotContain("exception-line")
            .And.NotContain("boom");
    }

    [Fact]
    public async Task Details_show_the_additional_columns_first_and_a_document_as_one_block()
    {
        var log = new CustomLog { Tenant = "north", Properties = "{\"OrderId\":1}", PropertyType = "json" };
        var other = new CustomLog { Properties = "not json", PropertyType = "json" };
        await using var factory = new RazorUiFactory(services => services.RegisterColumnsInfo<CustomLog>("fake"))
        {
            Provider = WithLogs(log, other)
        };

        var (_, body) = await GetAsync(factory, "ui/logs");

        Regex.Matches(body, "data-property=\"([^\"]*)\"").Select(m => m.Groups[1].Value)
            .Should().Equal("Tenant", "OrderId", "Properties");
        Regex.Matches(body, "data-action=\"copy-json\"").Should().ContainSingle();
        body.Should().MatchRegex("<pre[^>]*>not json</pre>");
    }

    [Fact]
    public async Task A_property_with_the_name_Properties_keeps_its_name()
    {
        var log = new LogModel { Level = "Error", Message = "m", Properties = "{\"Properties\":{\"a\":1}}", PropertyType = "json" };
        await using var factory = new RazorUiFactory { Provider = WithLogs(log) };

        var (_, body) = await GetAsync(factory, "ui/logs");

        body.Should().Contain("<dt>Properties</dt>").And.Contain("data-action=\"copy-json\"");
    }

    [Theory]
    [InlineData("", 1234, "1,234", "logs")]
    [InlineData("", 1, "1", "log")]
    [InlineData("range=15m", 2, "2", "logs in the last 15 minutes")]
    [InlineData("range=1h", 1, "1", "log in the last hour")]
    [InlineData("range=24h", 2, "2", "logs in the last 24 hours")]
    [InlineData("range=7d", 2, "2", "logs in the last 7 days")]
    [InlineData("startDate=2026-01-01", 2, "2", "logs in the selected period")]
    public async Task Logs_summary_names_the_range(string query, int total, string number, string caption)
    {
        var provider = WithLogs(Log());
        provider.Total = total;
        await using var factory = new RazorUiFactory { Provider = provider };

        var (_, body) = await GetAsync(factory, $"ui/logs?{query}");

        body.Should().MatchRegex($"<b>{number}</b>\\s*<span>{caption}</span>");
    }

    [Theory]
    [InlineData("", 0, "No logs found")]
    [InlineData("page=9", 20, "No logs on this page")]
    public async Task Logs_without_rows_say_why(string query, int total, string expected)
    {
        await using var factory = new RazorUiFactory { Provider = new FakeDataProvider { Total = total } };

        var (_, body) = await GetAsync(factory, $"ui/logs?{query}");

        body.Should().Contain(expected);
    }

    [Theory]
    [InlineData("ui/filters", HttpStatusCode.OK)]
    [InlineData("ui/logs", HttpStatusCode.OK)]
    [InlineData("ui/logs?startDate=2026-02-01&endDate=2026-01-01", HttpStatusCode.BadRequest)]
    [InlineData("ui/other", HttpStatusCode.NotFound)]
    public async Task Fragments_are_not_cached(string url, HttpStatusCode status)
    {
        // 403 and 500 are covered by the tests of those responses
        await using var factory = new RazorUiFactory();

        var (response, _) = await GetAsync(factory, url);

        response.StatusCode.Should().Be(status);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        response.Headers.Contains("blazor-enhanced-nav").Should().BeFalse();
    }

    [Theory]
    [InlineData("ui")]
    [InlineData("ui/other")]
    [InlineData("ui/logs/more")]
    public async Task Unknown_fragment_returns_404(string url)
    {
        await using var factory = new RazorUiFactory();

        var (response, body) = await GetAsync(factory, url);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        body.Should().BeEmpty();
    }

    [Theory]
    [InlineData("ui/filters")]
    [InlineData("ui/logs")]
    public async Task Only_get_reaches_fragments(string url)
    {
        await using var factory = new RazorUiFactory();

        var response = await factory.CreateClient().PostAsync($"/serilog-ui/{url}", null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).Should().BeEmpty();
        factory.Provider.CallCount.Should().Be(0);
    }

    // the fragments without the middleware, for what a test server cannot show
    private static (SerilogUiFragments, DefaultHttpContext) Direct(
        IServiceProvider services, CapturingLoggerProvider logs, params IDataProvider[] providers)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("localhost");
        context.Response.Body = new MemoryStream();
        var loggerFactory = LoggerFactory.Create(logging => logging.AddProvider(logs));

        var fragments = new SerilogUiFragments(
            new HttpContextAccessor { HttpContext = context },
            loggerFactory.CreateLogger<SerilogUiFragments>(),
            providers);
        fragments.SetOptions(new UiOptions(new ProvidersOptions()));

        return (fragments, context);
    }

    private static void AssertLabelled(string body)
    {
        var controls = Regex.Matches(body, "<(?:select|input)\\s[^>]*>").Select(m => m.Value).ToList();
        controls.Should().NotBeEmpty();
        foreach (var control in controls)
        {
            var id = Regex.Match(control, "\\sid=\"([^\"]+)\"").Groups[1].Value;
            body.Should().Contain($"<label for=\"{id}\"");
        }

        Regex.Matches(body, "<button[^>]*>").Select(m => m.Value)
            .Should().OnlyContain(button => button.Contains(" type=\""));
    }

    private class CustomLog : LogModel
    {
        [RemovedColumn] public override string? Exception { get; set; }

        public string? Tenant { get; set; }

        [CodeColumn(CodeType.Json)] public string? Payload { get; set; }
    }
}
