# serilog-ui

A simple Serilog log viewer for the following sinks:

- Serilog.Sinks.**MSSqlServer** ([Nuget](https://github.com/serilog/serilog-sinks-mssqlserver))
- Serilog.Sinks.**MySql** ([Nuget](https://github.com/saleem-mirza/serilog-sinks-mysql)) and Serilog.Sinks.**MariaDB** [Nuget](https://github.com/TeleSoftas/serilog-sinks-mariadb)
- Serilog.Sinks.**Postgresql** ([Nuget](https://github.com/b00ted/serilog-sinks-postgresql)) and Serilog.Sinks.**Postgresql.Alternative** ([Nuget](https://github.com/serilog-contrib/Serilog.Sinks.Postgresql.Alternative))
- Serilog.Sinks.**MongoDB** ([Nuget](https://github.com/serilog/serilog-sinks-mongodb))
- Serilog.Sinks.**ElasticSearch** ([Nuget](https://github.com/serilog/serilog-sinks-elasticsearch))
- Serilog.Sinks.**RavenDB** ([Nuget](https://github.com/ravendb/serilog-sinks-ravendb))
- Serilog.Sinks.**SQLite** ([Nuget](https://github.com/saleem-mirza/serilog-sinks-sqlite/))

## Quick start

Install the provider for the database that your logs are in. It brings in `Serilog.UI`, the log viewer itself.

| Database | Package |
|---|---|
| SQL Server | [Serilog.UI.MsSqlServerProvider](https://www.nuget.org/packages/Serilog.UI.MsSqlServerProvider) |
| MySQL, MariaDB | [Serilog.UI.MySqlProvider](https://www.nuget.org/packages/Serilog.UI.MySqlProvider) |
| PostgreSQL | [Serilog.UI.PostgreSqlProvider](https://www.nuget.org/packages/Serilog.UI.PostgreSqlProvider) |
| SQLite | [Serilog.UI.SqliteProvider](https://www.nuget.org/packages/Serilog.UI.SqliteProvider) |
| MongoDB | [Serilog.UI.MongoDbProvider](https://www.nuget.org/packages/Serilog.UI.MongoDbProvider) |
| Elasticsearch | [Serilog.UI.ElasticSearchProvider](https://www.nuget.org/packages/Serilog.UI.ElasticSearchProvider) |
| RavenDB | [Serilog.UI.RavenDbProvider](https://www.nuget.org/packages/Serilog.UI.RavenDbProvider) |

```powershell
dotnet add package Serilog.UI.MsSqlServerProvider --prerelease
```

Say where the logs are and who may read them, then add the page:

```csharp
using Serilog.Ui.Core.Extensions;
using Serilog.Ui.MsSqlServerProvider.Extensions;
using Serilog.Ui.Web.Extensions;

builder.Services.AddSerilogUi(options => options
    .AddScopedPolicyAuthFilter("LogReaders") // an authorization policy of your app
    .UseSqlServer(db => db
        .WithConnectionString(connectionString)
        .WithTable("Logs")));

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.UseSerilogUi(); // after authentication and authorization
```

Open `/serilog-ui/`. **Without a filter, everyone who can reach your app can read the logs**: see
[Security](https://github.com/serilog-contrib/serilog-ui/blob/master/docs/security.md).

Version 5 needs .NET 10 or .NET 11. It is in preview. The
[wiki](https://github.com/serilog-contrib/serilog-ui/wiki) describes version 4 and older, which get no more fixes.

## Documentation

- [Getting started](https://github.com/serilog-contrib/serilog-ui/blob/master/docs/getting-started.md): a working app in five minutes, without a database server
- [Providers](https://github.com/serilog-contrib/serilog-ui/blob/master/docs/providers.md): connect to each database, or to several
- [Configuration](https://github.com/serilog-contrib/serilog-ui/blob/master/docs/configuration.md): the address, the look, your own CSS and JavaScript
- [Security](https://github.com/serilog-contrib/serilog-ui/blob/master/docs/security.md): who may read the logs, ways to log in, a checklist for going live
- [Hosting](https://github.com/serilog-contrib/serilog-ui/blob/master/docs/hosting.md): another address, a proxy, large log tables
- [The Razor UI](https://github.com/serilog-contrib/serilog-ui/blob/master/docs/razor-ui.md): the new UI of version 5, and how to try it
- [Extending](https://github.com/serilog-contrib/serilog-ui/blob/master/docs/extending.md): extra columns, your own filters and providers
- [HTTP API](https://github.com/serilog-contrib/serilog-ui/blob/master/docs/http-api.md): read the logs from a script
- [Migrating to version 5](https://github.com/serilog-contrib/serilog-ui/blob/master/docs/migrating-to-v5.md)
- [Development](https://github.com/serilog-contrib/serilog-ui/blob/master/docs/development.md): build, test and try your changes
- [Releasing](https://github.com/serilog-contrib/serilog-ui/blob/master/docs/releasing.md): how each package is versioned and published
- [Changelog](https://github.com/serilog-contrib/serilog-ui/blob/master/CHANGELOG.md)

## Preview: the new Razor UI

The 5.0 previews contain a new, experimental UI that is rendered on the server with static Razor components. The React UI stays the default; call `UseRazorUi()` to try the new one.

[Read more about the Razor UI](https://github.com/serilog-contrib/serilog-ui/blob/master/docs/razor-ui.md)

## Issues and Contribution

Everything is welcome! See the [contribution guidelines](https://github.com/serilog-contrib/serilog-ui/blob/master/CONTRIBUTING.md) and [Development](https://github.com/serilog-contrib/serilog-ui/blob/master/docs/development.md).
