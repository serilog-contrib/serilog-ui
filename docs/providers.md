# Providers

A provider reads the logs that a Serilog sink wrote. Each provider is a package of its own, and it brings in
`Serilog.UI`.

| Logs written by | Package | Method |
|---|---|---|
| [Serilog.Sinks.MSSqlServer](https://github.com/serilog-mssql/serilog-sinks-mssqlserver) | `Serilog.UI.MsSqlServerProvider` | `UseSqlServer` |
| [Serilog.Sinks.MySQL](https://github.com/saleem-mirza/serilog-sinks-mysql) | `Serilog.UI.MySqlProvider` | `UseMySqlServer` |
| [Serilog.Sinks.MariaDB](https://github.com/TeleSoftas/serilog-sinks-mariadb) | `Serilog.UI.MySqlProvider` | `UseMariaDbServer` |
| [Serilog.Sinks.Postgresql.Alternative](https://github.com/serilog-contrib/Serilog.Sinks.Postgresql.Alternative) | `Serilog.UI.PostgreSqlProvider` | `UseNpgSql` |
| [Serilog.Sinks.SQLite](https://github.com/saleem-mirza/serilog-sinks-sqlite) | `Serilog.UI.SqliteProvider` | `UseSqliteServer` |
| [Serilog.Sinks.MongoDB](https://github.com/serilog/serilog-sinks-mongodb) | `Serilog.UI.MongoDbProvider` | `UseMongoDb` |
| [Serilog.Sinks.Elasticsearch](https://github.com/serilog-contrib/serilog-sinks-elasticsearch) | `Serilog.UI.ElasticSearchProvider` | `UseElasticSearchDb` |
| [Serilog.Sinks.RavenDB](https://github.com/ravendb/serilog-sinks-ravendb) | `Serilog.UI.RavenDbProvider` | `UseRavenDb` |

Every method is called inside `AddSerilogUi`. The methods are in the namespace
`Serilog.Ui.<provider>.Extensions`, such as `Serilog.Ui.MySqlProvider.Extensions`. For SQLite that is
`Serilog.Ui.SqliteDataProvider.Extensions`. The shared options, such as `WithConnectionString`, are in
`Serilog.Ui.Core.Extensions`. A missing required option stops the app at startup with an exception.

The MariaDB sink 1.0.1 and the RavenDB sink 3.0.0 fail to start in an app that also has the Elasticsearch sink 10,
because that one brings in `Serilog.Sinks.PeriodicBatching` 4. Use the Elasticsearch sink 9.0.3 in such an app.

## SQL Server

```csharp
builder.Services.AddSerilogUi(options => options
    .UseSqlServer(db => db
        .WithConnectionString(connectionString)
        .WithTable("Logs")));
```

`WithSchema` is optional. The default is `dbo`.

## MySQL and MariaDB

One package serves both sinks. Use the method that matches the sink, because the sinks name their columns
differently.

```csharp
builder.Services.AddSerilogUi(options => options
    .UseMySqlServer(db => db
        .WithConnectionString(connectionString)
        .WithTable("Logs")));
```

```csharp
builder.Services.AddSerilogUi(options => options
    .UseMariaDbServer(db => db
        .WithConnectionString(connectionString)
        .WithTable("Logs")));
```

## PostgreSQL

```csharp
builder.Services.AddSerilogUi(options => options
    .UseNpgSql(db => db
        .WithConnectionString(connectionString)
        .WithTable("logs")));
```

`WithSchema` is optional. The default is `public`.

The provider expects the columns of `Serilog.Sinks.Postgresql.Alternative`. For the older
[Serilog.Sinks.PostgreSQL](https://github.com/b00ted/serilog-sinks-postgresql), add
`.WithSinkType(PostgreSqlSinkType.SerilogSinksPostgreSQL)`. It is in the
namespace `Serilog.Ui.PostgreSqlProvider.Models`, and marked obsolete, because the sink is no longer maintained.

## SQLite

```csharp
builder.Services.AddSerilogUi(options => options
    .UseSqliteServer(db => db
        .WithConnectionString($"Data Source={path}")
        .WithTable("Logs")));
```

The package brings in the native SQLite library.

## MongoDB

```csharp
builder.Services.AddSerilogUi(options => options
    .UseMongoDb(db => db
        .WithConnectionString(connectionString)
        .WithDatabaseName("app")
        .WithCollectionName("logs")));
```

`WithDatabaseName` is not needed when the connection string names the database.

If your app registers an `IMongoClient` before it calls `AddSerilogUi`, the provider uses that client, and not the
connection string.

A text search needs a text index on `RenderedMessage`. The provider creates it with the first search. If the database
user may only read, create the index yourself:

```javascript
db.logs.createIndex({ RenderedMessage: "text" })
```

## Elasticsearch

```csharp
builder.Services.AddSerilogUi(options => options
    .UseElasticSearchDb(db => db
        .WithEndpoint(new Uri("http://localhost:9200"))
        .WithIndex("logs")));
```

The logs are always sorted by time. The other sort options are not available.

## RavenDB

```csharp
builder.Services.AddSerilogUi(options => options
    .UseRavenDb(db => db
        .WithDocumentStore(documentStore)));
```

`documentStore` is the `IDocumentStore` of your app, with its URLs and database set. `WithCollectionName` is optional.
The default is `LogEvents`.

## More than one source

Call as many methods as you need. The page then has a menu to switch between them.

```csharp
builder.Services.AddSerilogUi(options => options
    .UseSqlServer(db => db
        .WithConnectionString(shopConnectionString)
        .WithTable("Logs")
        .WithCustomProviderName("Shop"))
    .UseMongoDb(db => db
        .WithConnectionString(paymentsConnectionString)
        .WithCollectionName("logs")
        .WithCustomProviderName("Payments")));
```

For MongoDB, Elasticsearch and RavenDB, all sources of one kind have to be on the same server: two collections work, two
servers do not. The SQL databases have no such limit.

`WithCustomProviderName` sets the name in the menu. Without it, the name comes from the provider and its table, such
as `MsSQL.dbo.Logs`.

## Extra columns, or another database

- Your table has columns of its own, or you want to hide one: see [Extending](extending.md#extra-columns).
- Your logs are somewhere else: write [a provider of your own](extending.md#a-provider-of-your-own).
