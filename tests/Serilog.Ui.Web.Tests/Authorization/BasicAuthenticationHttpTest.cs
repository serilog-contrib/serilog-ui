using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Serilog.Ui.Core;
using Serilog.Ui.Core.Models;
using Serilog.Ui.Web.Extensions;
using Serilog.Ui.Web.Tests.Utilities;
using Xunit;

namespace Serilog.Ui.Web.Tests.Authorization;

[Trait("Ui-Authorization", "Web")]
public class BasicAuthenticationHttpTest
{
    private const string UserName = "user-sample";
    private const string Password = "password-sample";

    public static TheoryData<string, string?> DeniedRequests()
    {
        var data = new TheoryData<string, string?>();
        foreach (var path in new[] { "/serilog-ui/api/logs", "/serilog-ui/api/keys" })
        {
            data.Add(path, null);
            data.Add(path, "Bearer x");
            data.Add(path, Basic(UserName, "wrong"));
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(DeniedRequests))]
    public async Task Production_requests_without_valid_basic_credentials_are_forbidden(string path, string? authorization)
    {
        // Arrange
        using var factory = new BasicAuthFactory(Environments.Production);

        // Act
        var response = await SendAsync(factory, path, authorization);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.Content.ReadAsStringAsync()).Should().BeEmpty();
        await factory.Provider.DidNotReceiveWithAnyArgs().FetchDataAsync(default!, default);
    }

    [Theory]
    [InlineData("/serilog-ui/api/logs")]
    [InlineData("/serilog-ui/api/keys")]
    public async Task Production_requests_with_valid_basic_credentials_are_allowed(string path)
    {
        using var factory = new BasicAuthFactory(Environments.Production);

        var response = await SendAsync(factory, path, Basic(UserName, Password));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("/serilog-ui/api/logs")]
    [InlineData("/serilog-ui/api/keys")]
    public async Task Local_development_requests_need_no_login(string path)
    {
        using var factory = new BasicAuthFactory(Environments.Development);

        var response = await SendAsync(factory, path, null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static async Task<HttpResponseMessage> SendAsync(BasicAuthFactory factory, string path, string? authorization)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (authorization is not null) request.Headers.Authorization = AuthenticationHeaderValue.Parse(authorization);

        return await client.SendAsync(request);
    }

    private static string Basic(string userName, string password)
        => $"Basic {Convert.ToBase64String(Encoding.UTF8.GetBytes($"{userName}:{password}"))}";

    private sealed class BasicAuthFactory(string environment) : WebAppFactory.Default
    {
        public IDataProvider Provider { get; } = Substitute.For<IDataProvider>();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);

            builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SerilogUi:UserName"] = UserName,
                ["SerilogUi:Password"] = Password
            }));
        }

        protected override void WithTestServices(IServiceCollection services)
        {
            Provider.Name.Returns("substitute");
            Provider
                .FetchDataAsync(Arg.Any<FetchLogsQuery>(), Arg.Any<CancellationToken>())
                .Returns((Enumerable.Empty<LogModel>(), 0));

            services.AddSerilogUi(options =>
            {
                options.AddScopedBasicAuthFilter();
                options.Services.AddSingleton(Provider);
            });

            // WebSampleProgram drops the host arguments, so UseEnvironment would not reach the app
            var hostEnvironment = Substitute.For<IHostEnvironment>();
            hostEnvironment.EnvironmentName.Returns(environment);
            services.AddSingleton(hostEnvironment);
        }
    }
}
