using Serilog;
using Serilog.Events;
using Serilog.Ui.Web.Extensions;
using WebApp;

var builder = WebApplication.CreateBuilder(args);

// The providers that are enabled in appsettings.json. Providers.cs shows how to set up each of them.
await using var providers = await Providers.StartAsync(builder.Configuration);

builder.Services.AddSerilog(logger =>
{
    logger
        .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
        .WriteTo.Console();
    providers.WriteLogs(logger);
});

builder.Services.AddSerilogUi(options =>
{
    providers.ReadLogs(options);

    // Who may read the logs. Without a filter, everyone can. With more than one, all of them have to allow a request.
    // This one only allows requests from the same computer. Do not use it on a server.
    options.AddScopedAuthorizeLocalRequestsAuthFilter();

    // Users who meet an authorization policy of your app. Add the policy too:
    // builder.Services.AddAuthorizationBuilder().AddPolicy("LogReaders", policy => policy.RequireRole("Admin"));
    // options.AddScopedPolicyAuthFilter("LogReaders");

    // One user name and password: SerilogUi:UserName and SerilogUi:Password in the configuration.
    // Also set WithAuthenticationType(AuthenticationType.Basic) below.
    // options.AddScopedBasicAuthFilter();

    // A filter of your own: a class that implements IUiAuthorizationFilter or IUiAsyncAuthorizationFilter.
    // options.AddScopedSyncAuthFilter<OfficeHoursFilter>(); // using Serilog.Ui.Core.Extensions;
});

var app = builder.Build();

// If your app has them, these come before UseSerilogUi:
// app.UseStaticFiles();
// app.UseAuthentication(); // and builder.Services.AddAuthentication() with your way to log in
// app.UseAuthorization();

app.UseSerilogUi(options =>
{
    // The new UI. It is experimental. Remove these lines for the React UI, which has to be built first: docs/development.md
#pragma warning disable SERILOGUI001
    options.UseRazorUi();
#pragma warning restore SERILOGUI001

    // The address of the page. The default is "serilog-ui".
    // options.WithRoutePrefix("logs");

    // The path in front of it, when a proxy removes that path from the request.
    // options.WithServerSubPath("my-app");

    // Where the home button goes
    // options.WithHomeUrl("https://example.com");

    // How a user logs in on the page: Custom (your app does it), Basic or Jwt
    // options.WithAuthenticationType(AuthenticationType.Jwt); // using Serilog.Ui.Web.Models;

    // Runs the filters for the page too, not only for the logs
    // options.EnableAuthorizationOnAppRoutes();

    // How it looks
    // options.HideSerilogUiBrand();
    // options.WithExpandedDropdownsByDefault();

    // Your own files, from the folder wwwroot. They need app.UseStaticFiles().
    // options.InjectStylesheet("/css/logs.css");
    // options.InjectJavascript("/js/logs.js");
});

app.MapGet("/", () => Results.Redirect("/serilog-ui/"));

// Open this address to write some more logs
app.MapGet("/write-logs", (ILogger<Program> logger) =>
{
    WriteLogs(logger);
    return "Done. Open /serilog-ui/ to see the logs.";
});

WriteLogs(app.Services.GetRequiredService<ILogger<Program>>());

app.Run();

static void WriteLogs(Microsoft.Extensions.Logging.ILogger logger)
{
    var orderId = Random.Shared.Next(1000, 9999);

    logger.LogInformation("Order {OrderId} was placed by {Customer}", orderId, "Ada");
    logger.LogWarning("Payment for order {OrderId} took {Seconds} seconds", orderId, 12.5);

    try
    {
        throw new InvalidOperationException("The payment service does not answer.");
    }
    catch (InvalidOperationException exception)
    {
        logger.LogError(exception, "Order {OrderId} could not be paid", orderId);
    }
}
