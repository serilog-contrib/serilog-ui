using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Ui.Core;
using Serilog.Ui.Core.Interfaces;
using Serilog.Ui.Web.Extensions;
using Serilog.Ui.Web.Models;
using Serilog.Ui.Web.Tests.Utilities;

namespace Serilog.Ui.Web.Tests.RazorUi;

/// <summary>
/// Test host with the Razor UI enabled and a <see cref="FakeDataProvider"/> registered.
/// </summary>
internal class RazorUiFactory(Action<ISerilogUiOptionsBuilder>? services = null, Action<UiOptions>? ui = null)
    : WebApplicationFactory<WebSampleProgram>
{
    public FakeDataProvider Provider { get; init; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder
            .UseWebRoot(AppContext.BaseDirectory)
            .UseTestServer()
            .ConfigureTestServices(collection => collection.AddSerilogUi(options =>
            {
                options.Services.AddSingleton<IDataProvider>(Provider);
                services?.Invoke(options);
            }))
            .Configure(app => app.UseSerilogUi(options =>
            {
                options.UseRazorUi();
                ui?.Invoke(options);
            }));
    }
}
