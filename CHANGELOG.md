# Changelog

Older versions are on the [releases page](https://github.com/serilog-contrib/serilog-ui/releases).

## Version 5 (in preview, not yet published)

[Migrating to version 5](docs/migrating-to-v5.md) says what to change in your app.

### All packages

- **Breaking:** .NET 10 and .NET 11 only.
- **Breaking:** there is no `Serilog.UI.Domain` package any more. `Serilog.UI` contains its types, under the same
  namespaces.
- A provider package now brings in `Serilog.UI`.
- The documentation is in the folder [docs](docs/getting-started.md).

### Serilog.UI 5.0.0-preview.1

- New: a UI rendered on the server with static Razor components. It is experimental and off by default. See
  [The Razor UI](docs/razor-ui.md).

### Providers

- `Serilog.UI.MongoDbProvider` and `Serilog.UI.PostgreSqlProvider` 5.1.0-preview.1
- `Serilog.UI.ElasticSearchProvider`, `Serilog.UI.MsSqlServerProvider`, `Serilog.UI.MySqlProvider`,
  `Serilog.UI.RavenDbProvider` and `Serilog.UI.SqliteProvider` 5.0.0-preview.1
- `Serilog.UI.SqliteProvider` now brings in the native SQLite library. Without it, an app on .NET 11 that also uses
  `Serilog.Sinks.SQLite` 7 stopped at startup.
- `Serilog.UI.SqliteProvider`: the default name of a source is now `SQLite.main.Logs`. It was `SQLite.ununsed.Logs`. Saved
  links that contain the old name no longer find the source.
