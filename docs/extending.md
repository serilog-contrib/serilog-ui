# Extending

Everything on this page is in the package `Serilog.UI`. The provider packages bring it in.

## Extra columns

For SQL Server, PostgreSQL and MariaDB, the page can show columns that you added to the log table, and hide the
exception or the properties.

Derive a class from the log model of the provider, with a property for each extra column:

```csharp
using System.Text.Json.Serialization;
using Serilog.Ui.Core.Attributes;
using Serilog.Ui.Core.Models;
using Serilog.Ui.MsSqlServerProvider;

public class ShopLogModel : SqlServerLogModel
{
    public string? EnvironmentName { get; set; }

    public bool IsPaid { get; set; }

    [CodeColumn(CodeType.Json)]
    public string? Order { get; set; }

    [JsonIgnore, RemovedColumn]
    public override string? Properties { get; set; }
}
```

- `CodeColumn` shows a value as formatted JSON or XML.
- `RemovedColumn` hides a column. It works for `Exception` and `Properties`. `JsonIgnore` also keeps the value out of
  the JSON that the browser receives.

Pass the class to the provider:

```csharp
builder.Services.AddSerilogUi(options => options
    .UseSqlServer<ShopLogModel>(db => db
        .WithConnectionString(connectionString)
        .WithTable("Logs")));
```

| Provider | Base class | Method |
|---|---|---|
| SQL Server | `SqlServerLogModel` | `UseSqlServer<T>` |
| PostgreSQL | `PostgresLogModel` | `UseNpgSql<T>` |
| MariaDB | `MySqlLogModel` | `UseMariaDbServer<T>` |

The sample [WebApi](../samples/WebApi) uses extra columns.

## A filter of your own

Implement `IUiAuthorizationFilter`, or `IUiAsyncAuthorizationFilter` when you have to wait for something:

```csharp
using Serilog.Ui.Core.Interfaces;

public class OfficeHoursFilter(TimeProvider time) : IUiAuthorizationFilter
{
    public bool Authorize() => time.GetLocalNow().Hour is >= 9 and < 17;
}
```

```csharp
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSerilogUi(options => options
    .AddScopedPolicyAuthFilter("LogReaders")
    .AddScopedSyncAuthFilter<OfficeHoursFilter>()
    .UseSqlServer(db => db.WithConnectionString(connectionString).WithTable("Logs")));
```

A filter gets its dependencies from the services. To read the request, ask for `IHttpContextAccessor`. All filters have
to allow a request, as [Security](security.md) explains.

## A provider of your own

Implement `IDataProvider` to read logs from another place:

```csharp
using Serilog.Ui.Core;
using Serilog.Ui.Core.Models;

public class MemoryLogProvider(IReadOnlyList<LogModel> logs) : IDataProvider
{
    public string Name => "Memory";

    public Task<(IEnumerable<LogModel> results, int total)> FetchDataAsync(
        FetchLogsQuery query, CancellationToken cancellationToken = default)
    {
        var matches = logs
            .Where(log => query.Level is null || log.Level == query.Level)
            .Where(log => query.SearchCriteria is null || log.Message?.Contains(query.SearchCriteria) == true)
            .Where(log => query.StartDate is null || log.Timestamp >= query.StartDate)
            .Where(log => query.EndDate is null || log.Timestamp <= query.EndDate)
            .OrderByDescending(log => log.Timestamp)
            .ToList();

        var start = query.Page * query.Count;
        var page = matches
            .Skip(start)
            .Take(query.Count)
            .Select((log, index) => log.SetRowNo(start, index))
            .ToList();

        return Task.FromResult(((IEnumerable<LogModel>)page, matches.Count));
    }
}
```

Register it next to the other providers:

```csharp
builder.Services.AddSerilogUi(options =>
    options.Services.AddScoped<IDataProvider>(_ => new MemoryLogProvider(logs)));
```

- `Name` has to be unique. It is what the page shows in the menu of sources.
- `query.Page` starts at 0. `query.CurrentPage` starts at 1.
- `total` is the number of matches on all pages.
- `query.SortOn` and `query.SortBy` hold the order that the user chose. The example ignores them, so it should also call
  `options.RegisterDisabledSortForProviderKey("Memory")`, which takes the sort options off the page.

If your provider is useful for others, please open a pull request.
