using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Serilog.Ui.Core.Extensions;
using Serilog.Ui.Web.Extensions;
using Serilog.Ui.Web.Models;
using Serilog.Ui.Web.Tests.Utilities;
using Serilog.Ui.Web.Tests.Utilities.Authorization;
using Xunit;

namespace Serilog.Ui.Web.Tests.RazorUi;

[Trait("Ui-RazorUi", "Web")]
public class ShellTest
{
    private static async Task<string> GetShellAsync(RazorUiFactory factory)
    {
        var response = await factory.CreateClient().GetAsync("/serilog-ui/");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        return await response.Content.ReadAsStringAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Forms_render_the_same_in_a_host_with_its_own_razor_components(bool hostHasComponents)
    {
        // a host with Blazor registers a navigation manager, which only its own renderer sets up
        await using var factory = new RazorUiFactory(
            services =>
            {
                if (hostHasComponents) services.Services.AddRazorComponents();
            },
            ui => ui.WithAuthenticationType(AuthenticationType.Jwt));

        var body = await GetShellAsync(factory);
        var filters = await factory.CreateClient().GetAsync("/serilog-ui/ui/filters");

        body.Should().Contain("<form method=\"dialog\" action=\"/serilog-ui/\">");
        filters.StatusCode.Should().Be(HttpStatusCode.OK);
        (await filters.Content.ReadAsStringAsync()).Should().StartWith("<form id=\"filter-form\" action=\"/serilog-ui/ui/filters\">");
    }

    [Fact]
    public async Task Shell_has_no_protected_data()
    {
        await using var factory = new RazorUiFactory { Provider = new FakeDataProvider("secret-db") };

        var body = await GetShellAsync(factory);

        body.Should().Contain("class=\"serilog-ui-app\"").And.NotContain("secret-db");
        factory.Provider.CallCount.Should().Be(0);
    }

    [Theory]
    [InlineData(AuthenticationType.Custom, false)]
    [InlineData(AuthenticationType.Basic, true)]
    [InlineData(AuthenticationType.Jwt, true)]
    public async Task Shell_exposes_the_contract_used_by_the_script(AuthenticationType authType, bool hasLogin)
    {
        await using var factory = new RazorUiFactory(ui: ui => ui.WithAuthenticationType(authType));

        var body = await GetShellAsync(factory);

        body.Should()
            .Contain("data-base-path=\"/serilog-ui\"")
            .And.Contain($"data-auth-type=\"{authType}\"")
            .And.Contain("data-blocked=\"false\"")
            .And.Contain("id=\"filters\"")
            .And.Contain("id=\"logs\"")
            .And.Contain("id=\"notifications\"")
            .And.Contain("id=\"access-denied\" hidden")
            .And.Contain("id=\"summary\"")
            .And.MatchRegex("<link rel=\"icon\" type=\"image/svg&#x2B;xml\" href=\"/serilog-ui/assets/favicon\\.svg\\?v=[^\"]+\"")
            .And.MatchRegex("<link rel=\"stylesheet\" href=\"/serilog-ui/assets/serilog-ui\\.css\\?v=[^\"]+\"")
            .And.MatchRegex("<script src=\"/serilog-ui/assets/serilog-ui-theme\\.js\\?v=[^\"]+\"></script>")
            .And.MatchRegex("<script type=\"module\" src=\"/serilog-ui/assets/serilog-ui\\.js\\?v=[^\"]+\"></script>");
        body.Contains("<dialog id=\"login\"").Should().Be(hasLogin);
        body.Should().Contain("<dialog id=\"details\"").And.Contain("<option value=\"900\">15m</option>");
    }

    [Fact]
    public async Task Shell_injects_head_and_body_content()
    {
        await using var factory = new RazorUiFactory(ui: ui => ui.InjectStylesheet("/a.css").InjectJavascript("/b.js"));

        var body = await GetShellAsync(factory);

        body.Should()
            .Contain("<link href='/a.css' rel='stylesheet' media='screen' type='text/css' />")
            .And.Contain("<script src='/b.js' type='text/javascript'></script>");
    }

    [Fact]
    public async Task Shell_encodes_home_url()
    {
        await using var factory = new RazorUiFactory(ui: ui => ui.WithHomeUrl("/\"><script>x</script>"));

        var body = await GetShellAsync(factory);

        body.Should().NotContain("<script>x");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shell_hides_brand_when_asked(bool hide)
    {
        await using var factory = new RazorUiFactory(ui: ui =>
        {
            if (hide) ui.HideSerilogUiBrand();
        });

        var body = await GetShellAsync(factory);

        body.Contains(">Serilog UI</a>").Should().Be(!hide);
    }

    [Fact]
    public async Task Blocked_shell_returns_200_and_flag()
    {
        await using var factory = new RazorUiFactory(
            services => services.AddScopedSyncAuthFilter<ForbidLocalRequestFilter>(),
            ui => ui.EnableAuthorizationOnAppRoutes());

        var body = await GetShellAsync(factory);

        body.Should()
            .Contain("data-blocked=\"true\"")
            .And.Contain("id=\"access-denied\"")
            .And.NotContain("id=\"access-denied\" hidden");
    }

    [Theory]
    [InlineData("serilog-ui.js", "text/javascript")]
    [InlineData("serilog-ui-theme.js", "text/javascript")]
    [InlineData("serilog-ui.css", "text/css")]
    [InlineData("favicon.svg", "image/svg+xml")]
    public async Task Assets_are_served_with_content_type(string asset, string contentType)
    {
        await using var factory = new RazorUiFactory();

        var response = await factory.CreateClient().GetAsync($"/serilog-ui/assets/{asset}?v=1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be(contentType);
    }

    [Fact]
    public async Task Shell_is_not_blazor_enhanced_nav()
    {
        await using var factory = new RazorUiFactory();

        var response = await factory.CreateClient().GetAsync("/serilog-ui/");

        response.Headers.Contains("blazor-enhanced-nav").Should().BeFalse();
        response.Content.Headers.Contains("blazor-enhanced-nav").Should().BeFalse();
    }

    [Fact]
    public async Task Shell_is_not_cached()
    {
        await using var factory = new RazorUiFactory();

        var response = await factory.CreateClient().GetAsync("/serilog-ui/");

        response.Headers.CacheControl!.NoStore.Should().BeTrue();
    }

    [Fact]
    public async Task Redirect_keeps_the_server_sub_path()
    {
        await using var factory = new RazorUiFactory(ui: ui => ui.WithServerSubPath("logs/"));
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/serilog-ui?table=a");

        response.StatusCode.Should().Be(HttpStatusCode.MovedPermanently);
        response.Headers.Location!.OriginalString.Should().Be("/logs/serilog-ui/?table=a");
    }

    [Fact]
    public async Task React_stays_default()
    {
        await using var factory = new WebAppFactory.Default();
        HttpClient client = factory.CreateClient();

        await client.GetAsync("/serilog-ui/");
        await client.GetAsync("/serilog-ui/ui/logs");

        factory.appStreamLoader.Received(2).GetIndex();
    }
}
