using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Serilog.Ui.Core;
using Serilog.Ui.Core.Interfaces;
using Serilog.Ui.Web.Extensions;
using Serilog.Ui.Web.Models;
using Serilog.Ui.Web.Tests.RazorUi;
using Xunit;

namespace Serilog.Ui.Web.Browser.Tests;

/// <summary>
/// The Razor UI served by Kestrel on a free loopback port, and a headless Chromium to open it with.
/// </summary>
public sealed class BrowserHost : IAsyncLifetime
{
    private readonly List<WebApplication> _apps = [];
    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;

    public string BaseUrl { get; private set; } = null!;

    internal FakeDataProvider Provider { get; } = new();

    public async Task InitializeAsync()
    {
        BaseUrl = await StartAppAsync();

        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync();
    }

    /// <summary>
    /// Starts one more app with the same provider and returns the URL of its dashboard. It runs until the host is disposed.
    /// </summary>
    internal async Task<string> StartAppAsync(
        Action<ISerilogUiOptionsBuilder>? services = null,
        Action<UiOptions>? ui = null,
        string environment = "Production",
        Dictionary<string, string?>? configuration = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration.AddInMemoryCollection(configuration);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSerilogUi(options =>
        {
            options.Services.AddSingleton<IDataProvider>(Provider);
            services?.Invoke(options);
        });

        var app = builder.Build();
        _apps.Add(app);
        app.UseSerilogUi(options =>
        {
            options.UseRazorUi();
            ui?.Invoke(options);
        });
        await app.StartAsync();

        return $"{app.Urls.First()}/serilog-ui";
    }

    /// <summary>
    /// Opens a page in its own browser context. Time zone and locale are fixed unless given,
    /// so the tests don't depend on the machine. Closing the context is up to the caller.
    /// </summary>
    public async Task<IPage> NewPageAsync(string timeZone = "UTC", ViewportSize? viewport = null)
    {
        var context = await _browser.NewContextAsync(new BrowserNewContextOptions
        {
            TimezoneId = timeZone,
            Locale = "en-US",
            ViewportSize = viewport ?? new ViewportSize { Width = 1280, Height = 800 }
        });

        return await context.NewPageAsync();
    }

    public async Task DisposeAsync()
    {
        await _browser.DisposeAsync();
        _playwright.Dispose();
        foreach (var app in _apps) await app.DisposeAsync();
    }
}
