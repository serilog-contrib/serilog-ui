# Getting started

Build a small web app that writes its logs to SQLite and shows them at `/serilog-ui`.
It takes about five minutes. You need the .NET 10 or the .NET 11 SDK, and no database server.

> Version 5 is in preview. Until 5.0.0 is out, install the packages with `--prerelease`, as below.

## 1. Create the app

```powershell
dotnet new web -n MyLogs
```

```powershell
cd MyLogs
```

```powershell
dotnet add package Serilog.AspNetCore
```

```powershell
dotnet add package Serilog.Sinks.SQLite
```

```powershell
dotnet add package Serilog.UI.SqliteProvider --prerelease
```

The provider package brings in `Serilog.UI`, the log viewer itself. You need one provider package for each kind of
database you read logs from. [Providers](providers.md) lists them all.

## 2. Write logs, and show them

Replace `Program.cs` with:

```csharp
using Serilog;
using Serilog.Ui.Core.Extensions;
using Serilog.Ui.SqliteDataProvider.Extensions;
using Serilog.Ui.Web.Extensions;

var builder = WebApplication.CreateBuilder(args);

var database = Path.Combine(builder.Environment.ContentRootPath, "logs.db");

builder.Services.AddSerilog(logger => logger
    .WriteTo.Console()
    .WriteTo.SQLite(database, tableName: "Logs"));

builder.Services.AddSerilogUi(options => options
    .AddScopedAuthorizeLocalRequestsAuthFilter()
    .UseSqliteServer(db => db
        .WithConnectionString($"Data Source={database}")
        .WithTable("Logs")));

var app = builder.Build();

app.UseSerilogUi();

app.MapGet("/", (ILogger<Program> logger) =>
{
    logger.LogInformation("Somebody said hello");
    return "Hello!";
});

app.Run();
```

- `AddSerilogUi` says where the logs are and who may read them.
- `AddScopedAuthorizeLocalRequestsAuthFilter` only lets requests from your own computer read the logs. **Without a
  filter, everyone who can reach the app can read them.** [Security](security.md) has the filters for a real app.
- `UseSerilogUi` serves the page. In an app with authentication, call it after `UseAuthentication` and
  `UseAuthorization`.

## 3. Open the page

```powershell
dotnet run
```

Open the address that the console shows, a few times, to write some logs. Then open the same address with
`/serilog-ui/` at the end. The sink writes in batches, so a new log can take a few seconds to appear.

## Next

- [Providers](providers.md): connect to the database your logs are in
- [Security](security.md): decide who may read the logs, before you deploy
- [Configuration](configuration.md): the address, the look, your own CSS and JavaScript
- [The Razor UI](razor-ui.md): try the new UI of version 5
