# serilog-ui ![GitHub release (latest by date)](https://img.shields.io/github/v/release/serilog-contrib/serilog-ui?label=latest%20release) [![](https://img.shields.io/nuget/dt/serilog.ui.svg?label=nuget%20downloads)](https://www.nuget.org/packages/Serilog.UI)

[![CI](https://github.com/serilog-contrib/serilog-ui/actions/workflows/ci.yml/badge.svg?branch=master)](https://github.com/serilog-contrib/serilog-ui/actions/workflows/ci.yml)
[![.NET coverage](https://sonarcloud.io/api/project_badges/measure?project=followynne_serilog-ui&metric=coverage)](https://sonarcloud.io/summary/new_code?id=followynne_serilog-ui)
[![JavaScript coverage](https://sonarcloud.io/api/project_badges/measure?project=followynne_serilog-ui_assets&metric=coverage)](https://sonarcloud.io/summary/new_code?id=followynne_serilog-ui_assets)

A simple Serilog log viewer for the following sinks:

- Serilog.Sinks.**MSSqlServer** ([Nuget](https://github.com/serilog/serilog-sinks-mssqlserver))
- Serilog.Sinks.**MySql** ([Nuget](https://github.com/saleem-mirza/serilog-sinks-mysql)) and Serilog.Sinks.**MariaDB** [Nuget](https://github.com/TeleSoftas/serilog-sinks-mariadb)
- Serilog.Sinks.**Postgresql** ([Nuget](https://github.com/b00ted/serilog-sinks-postgresql)) and Serilog.Sinks.**Postgresql.Alternative** ([Nuget](https://github.com/serilog-contrib/Serilog.Sinks.Postgresql.Alternative))
- Serilog.Sinks.**MongoDB** ([Nuget](https://github.com/serilog/serilog-sinks-mongodb))
- Serilog.Sinks.**ElasticSearch** ([Nuget](https://github.com/serilog/serilog-sinks-elasticsearch))
- Serilog.Sinks.**RavenDB** ([Nuget](https://github.com/ravendb/serilog-sinks-ravendb))
- Serilog.Sinks.**SQLite** ([Nuget](https://github.com/saleem-mirza/serilog-sinks-sqlite/))

<img src="https://raw.githubusercontent.com/serilog-contrib/serilog-ui/master/assets/serilog-ui-v3.jpg" width="100%" />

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
[Security](docs/security.md).

Version 5 needs .NET 10 or .NET 11. It is in preview. The
[wiki](https://github.com/serilog-contrib/serilog-ui/wiki) describes version 4 and older, which get no more fixes.

## Documentation

- [Getting started](docs/getting-started.md): a working app in five minutes, without a database server
- [Providers](docs/providers.md): connect to each database, or to several
- [Configuration](docs/configuration.md): the address, the look, your own CSS and JavaScript
- [Security](docs/security.md): who may read the logs, ways to log in, a checklist for going live
- [Hosting](docs/hosting.md): another address, a proxy, large log tables
- [The Razor UI](docs/razor-ui.md): the new UI of version 5, and how to try it
- [Extending](docs/extending.md): extra columns, your own filters and providers
- [HTTP API](docs/http-api.md): read the logs from a script
- [Migrating to version 5](docs/migrating-to-v5.md)
- [Development](docs/development.md): build, test and try your changes
- [Releasing](docs/releasing.md): how each package is versioned and published
- [Changelog](CHANGELOG.md)

## Preview: the new Razor UI

Version 5.0 is getting a new UI, rendered on the server with static Razor components. You can already try it in the 5.0 previews of _Serilog.UI_. The React UI stays the default.

<img src="https://raw.githubusercontent.com/serilog-contrib/serilog-ui/master/assets/serilog-ui-razor-preview.png" width="100%" alt="The Razor UI with a list of logs and the details of an error" />

To turn it on, call `UseRazorUi()`:

```csharp
#pragma warning disable SERILOGUI001 // the Razor UI is experimental
app.UseSerilogUi(options => options.UseRazorUi());
#pragma warning restore SERILOGUI001
```

It is **experimental**: it can still change between previews, and so can this method. That is why the compiler reports `SERILOGUI001` until you suppress it.

[The Razor UI](docs/razor-ui.md) says what is new, what is different, and which browsers it needs.

## Issues and Contribution

Everything is welcome! :trophy: See the [contribution guidelines](CONTRIBUTING.md) and [Development](docs/development.md). Please report a vulnerability [in private](SECURITY.md).

## License

See [LICENSE](https://github.com/serilog-contrib/serilog-ui/blob/master/LICENSE).

## Project Sponsors

<a href="https://www.jetbrains.com/" target="_blank"><img src="https://resources.jetbrains.com/storage/products/company/brand/logos/jb_beam.svg" style="width:120px"/></a>

## Contributors

<!-- ALL-CONTRIBUTORS-LIST:START - Do not remove or modify this section -->
<!-- prettier-ignore-start -->
<!-- markdownlint-disable -->
<table>
  <tbody>
    <tr>
      <td align="center" valign="top" width="10%"><a href="https://stackoverflow.com/users/1385614/mohsen-esmailpour"><img src="https://avatars.githubusercontent.com/u/1659032?v=4?s=60" width="60px;" alt="Mohsen Esmailpour"/><br /><sub><b>Mohsen Esmailpour</b></sub></a><br /><a href="https://github.com/serilog-contrib/serilog-ui/commits?author=mo-esmp" title="Code">💻</a> <a href="#projectManagement-mo-esmp" title="Project Management">📆</a> <a href="https://github.com/serilog-contrib/serilog-ui/commits?author=mo-esmp" title="Tests">⚠️</a></td>
      <td align="center" valign="top" width="10%"><a href="https://www.matteogregoricchio.com/"><img src="https://avatars.githubusercontent.com/u/32459930?v=4?s=60" width="60px;" alt="Matteo Gregoricchio"/><br /><sub><b>Matteo Gregoricchio</b></sub></a><br /><a href="https://github.com/serilog-contrib/serilog-ui/commits?author=followynne" title="Code">💻</a> <a href="https://github.com/serilog-contrib/serilog-ui/commits?author=followynne" title="Documentation">📖</a> <a href="https://github.com/serilog-contrib/serilog-ui/commits?author=followynne" title="Tests">⚠️</a></td>
      <td align="center" valign="top" width="10%"><a href="https://github.com/sommmen"><img src="https://avatars.githubusercontent.com/u/8641495?v=4?s=60" width="60px;" alt="sommmen"/><br /><sub><b>sommmen</b></sub></a><br /><a href="https://github.com/serilog-contrib/serilog-ui/commits?author=sommmen" title="Code">💻</a></td>
      <td align="center" valign="top" width="10%"><a href="http://igecelabs.net/"><img src="https://avatars.githubusercontent.com/u/2063980?v=4?s=60" width="60px;" alt="Israel Gómez de Celis"/><br /><sub><b>Israel Gómez de Celis</b></sub></a><br /><a href="https://github.com/serilog-contrib/serilog-ui/commits?author=igece" title="Code">💻</a></td>
      <td align="center" valign="top" width="10%"><a href="https://github.com/traien"><img src="https://avatars.githubusercontent.com/u/16708328?v=4?s=60" width="60px;" alt="Osama Bashir"/><br /><sub><b>Osama Bashir</b></sub></a><br /><a href="https://github.com/serilog-contrib/serilog-ui/commits?author=traien" title="Code">💻</a></td>
      <td align="center" valign="top" width="10%"><a href="https://rmauro.dev/"><img src="https://avatars.githubusercontent.com/u/3687018?v=4?s=60" width="60px;" alt="Ricardo"/><br /><sub><b>Ricardo</b></sub></a><br /><a href="https://github.com/serilog-contrib/serilog-ui/commits?author=ricardodemauro" title="Code">💻</a></td>
      <td align="center" valign="top" width="10%"><a href="https://github.com/hansoncaleb"><img src="https://avatars.githubusercontent.com/u/8008108?v=4?s=60" width="60px;" alt="Caleb Hanson"/><br /><sub><b>Caleb Hanson</b></sub></a><br /><a href="https://github.com/serilog-contrib/serilog-ui/commits?author=hansoncaleb" title="Code">💻</a></td>
      <td align="center" valign="top" width="10%"><a href="https://github.com/Millarex"><img src="https://avatars.githubusercontent.com/u/55946676?v=4?s=60" width="60px;" alt="Aleksei"/><br /><sub><b>Aleksei</b></sub></a><br /><a href="https://github.com/serilog-contrib/serilog-ui/commits?author=Millarex" title="Code">💻</a></td>
      <td align="center" valign="top" width="10%"><a href="https://github.com/chaadfh"><img src="https://avatars.githubusercontent.com/u/133214342?v=4?s=60" width="60px;" alt="chaadfh"/><br /><sub><b>chaadfh</b></sub></a><br /><a href="https://github.com/serilog-contrib/serilog-ui/commits?author=chaadfh" title="Code">💻</a></td>
      <td align="center" valign="top" width="10%"><a href="https://github.com/phillduffy"><img src="https://avatars.githubusercontent.com/u/710550?v=4?s=60" width="60px;" alt="Phill Duffy"/><br /><sub><b>Phill Duffy</b></sub></a><br /><a href="https://github.com/serilog-contrib/serilog-ui/commits?author=phillduffy" title="Code">💻</a></td>
    </tr>
    <tr>
      <td align="center" valign="top" width="10%"><a href="https://github.com/uthmanrahimi"><img src="https://avatars.githubusercontent.com/u/45357615?v=4?s=60" width="60px;" alt="Uthman"/><br /><sub><b>Uthman</b></sub></a><br /><a href="https://github.com/serilog-contrib/serilog-ui/commits?author=uthmanrahimi" title="Code">💻</a></td>
      <td align="center" valign="top" width="10%"><a href="https://github.com/jorgevp"><img src="https://avatars.githubusercontent.com/u/3268148?v=4?s=60" width="60px;" alt="jorgevp"/><br /><sub><b>jorgevp</b></sub></a><br /><a href="https://github.com/serilog-contrib/serilog-ui/commits?author=jorgevp" title="Code">💻</a></td>
      <td align="center" valign="top" width="10%"><a href="https://github.com/kzeedev"><img src="https://avatars.githubusercontent.com/u/126519308?v=4?s=60" width="60px;" alt="kzeedev"/><br /><sub><b>KZee</b></sub></a><br /><a href="https://github.com/serilog-contrib/serilog-ui/commits?author=kzeedev" title="Code">💻</a></td>
    </tr>
  </tbody>
</table>

<!-- markdownlint-restore -->
<!-- prettier-ignore-end -->

<!-- ALL-CONTRIBUTORS-LIST:END -->
