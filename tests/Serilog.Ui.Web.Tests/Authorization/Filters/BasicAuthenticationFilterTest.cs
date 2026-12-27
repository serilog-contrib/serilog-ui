using System.Net;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Serilog.Ui.Web.Authorization.Filters;
using Xunit;

namespace Serilog.Ui.Web.Tests.Authorization.Filters;

[Trait("Ui-Authorization-Filters", "Web")]
public class BasicAuthenticationFilterTest
{
    [Fact]
    public async Task Authorize_returns_false_on_not_basic_authorization()
    {
        // Arrange
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers.Authorization = "Bearer my-token";
        var contextAccessor = Substitute.For<IHttpContextAccessor>();
        contextAccessor.HttpContext.Returns(httpContext);

        var service = Substitute.For<IBasicAuthenticationService>();

        var filter = new BasicAuthenticationFilter(contextAccessor, service);

        // Act
        var result = await filter.AuthorizeAsync();

        // Assert
        result.Should().BeFalse();
        await service.DidNotReceiveWithAnyArgs().CanAccessAsync(default!);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Authorize_with_implementation_returns_implementation_result(bool isAuth)
    {
        // Arrange
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers.Authorization = "Basic something";
        var contextAccessor = Substitute.For<IHttpContextAccessor>();
        contextAccessor.HttpContext.Returns(httpContext);
        var basicService = Substitute.For<IBasicAuthenticationService>();
        basicService.CanAccessAsync(Arg.Any<AuthenticationHeaderValue>()).Returns(Task.FromResult(isAuth));

        var filter = new BasicAuthenticationFilter(contextAccessor, basicService);

        // Act
        var result = await filter.AuthorizeAsync();

        // Assert
        result.Should().Be(isAuth);
        await basicService.Received().CanAccessAsync(Arg.Any<AuthenticationHeaderValue>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Basic a, Basic b")]
    public async Task Authorize_returns_false_on_missing_or_malformed_header(string? header)
    {
        var httpContext = new DefaultHttpContext();
        if (header is not null) httpContext.Request.Headers.Authorization = header;
        var accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns(httpContext);
        var service = Substitute.For<IBasicAuthenticationService>();

        var result = await new BasicAuthenticationFilter(accessor, service).AuthorizeAsync();

        result.Should().BeFalse();
        await service.DidNotReceiveWithAnyArgs().CanAccessAsync(default!);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Basic a, Basic b")]
    [InlineData("Bearer my-token")]
    public async Task Authorize_allows_local_development_requests_without_basic_credentials(string? header)
    {
        var service = Substitute.For<IBasicAuthenticationService>();
        var filter = CreateFilter(CreateContext(header), service, Environments.Development);

        var result = await filter.AuthorizeAsync();

        result.Should().BeTrue();
        await service.DidNotReceiveWithAnyArgs().CanAccessAsync(default!);
    }

    [Theory]
    // not development
    [InlineData("Production", "127.0.0.1", null)]
    [InlineData("Staging", "127.0.0.1", null)]
    [InlineData(null, "127.0.0.1", null)]
    // not local
    [InlineData("Development", "203.0.113.5", null)]
    [InlineData("Development", "127.0.0.1", "203.0.113.5")]
    public async Task Authorize_requires_basic_credentials_outside_local_development(
        string? environment, string remoteIp, string? forwardedFor)
    {
        foreach (var header in new[] { null, "", "Basic a, Basic b", "Bearer my-token" })
        {
            var httpContext = CreateContext(header);
            httpContext.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);
            if (forwardedFor is not null) httpContext.Request.Headers["X-Forwarded-For"] = forwardedFor;
            var service = Substitute.For<IBasicAuthenticationService>();

            var result = await CreateFilter(httpContext, service, environment).AuthorizeAsync();

            result.Should().BeFalse($"header was '{header}'");
            await service.DidNotReceiveWithAnyArgs().CanAccessAsync(default!);
        }
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Development", false)]
    [InlineData("Production", true)]
    [InlineData("Production", false)]
    public async Task Authorize_returns_implementation_result_for_basic_header_in_any_environment(string environment, bool isAuth)
    {
        // a wrong password is denied also for local development requests
        var service = Substitute.For<IBasicAuthenticationService>();
        service.CanAccessAsync(Arg.Any<AuthenticationHeaderValue>()).Returns(Task.FromResult(isAuth));
        var filter = CreateFilter(CreateContext("basic something"), service, environment);

        var result = await filter.AuthorizeAsync();

        result.Should().Be(isAuth);
        await service.Received().CanAccessAsync(Arg.Any<AuthenticationHeaderValue>());
    }

    private static DefaultHttpContext CreateContext(string? header)
    {
        var httpContext = new DefaultHttpContext();
        if (header is not null) httpContext.Request.Headers.Authorization = header;

        return httpContext;
    }

    private static BasicAuthenticationFilter CreateFilter(
        HttpContext httpContext, IBasicAuthenticationService service, string? environmentName)
    {
        var accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns(httpContext);

        IHostEnvironment? environment = null;
        if (environmentName is not null)
        {
            environment = Substitute.For<IHostEnvironment>();
            environment.EnvironmentName.Returns(environmentName);
        }

        return new BasicAuthenticationFilter(accessor, service, environment);
    }
}