# Migrating to version 5

Most apps only need new package versions. The methods and the addresses are the same as in version 4.

## 1. Check your framework

Version 5 runs on .NET 10 and .NET 11 only. Version 4 gets no more fixes, so plan the
update of an app on .NET 8 or .NET 9.

## 2. Update the packages

Update `Serilog.UI` and your provider packages at the same time.

| Package | Version |
|---|---|
| `Serilog.UI` | 5.0 |
| `Serilog.UI.ElasticSearchProvider` | 5.0 |
| `Serilog.UI.MongoDbProvider` | 5.1 |
| `Serilog.UI.MsSqlServerProvider` | 5.0 |
| `Serilog.UI.MySqlProvider` | 5.0 |
| `Serilog.UI.PostgreSqlProvider` | 5.1 |
| `Serilog.UI.RavenDbProvider` | 5.0 |
| `Serilog.UI.SqliteProvider` | 5.0 |

`MongoDbProvider` and `PostgreSqlProvider` start at 5.1, because their 5.0.0 was already released for version 4 of the
UI. From here on, each package has its own version and is released when it changes.

A provider package now brings in `Serilog.UI`. You can remove your own reference to `Serilog.UI`, or keep it.

## 3. Remove `Serilog.UI.Domain`

There is no `Serilog.UI.Domain` package any more. Its types, such as `IDataProvider` and `LogModel`, are now in
`Serilog.UI`. The namespaces are the same, so your code does not change.

- If your project references `Serilog.UI.Domain`, remove it and reference `Serilog.UI`.
- If you maintain a provider or a filter in a library, do the same, and build it for .NET 10 or later.

## 4. Try the Razor UI

Version 5 contains a new UI. The React UI is still the default. [The Razor UI](razor-ui.md) says how to turn it on and
what is different.

## Coming from version 3 or older

First follow [Migrate v2 to v3](https://github.com/serilog-contrib/serilog-ui/wiki/Migrate-v2-=--v3) in the wiki. The
wiki describes versions 2 to 4. This folder describes version 5.
