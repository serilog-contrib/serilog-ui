using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Data.Sqlite;
using MongoDB.Driver;
using Raven.Client.Documents;
using Raven.Client.ServerWide;
using Raven.Client.ServerWide.Operations;
using Serilog;
using Serilog.Sinks.Elasticsearch;
using Serilog.Sinks.MariaDB;
using Serilog.Sinks.MariaDB.Extensions;
using Serilog.Sinks.MSSqlServer;
using Serilog.Sinks.PostgreSQL.ColumnWriters;
using Serilog.Ui.Core.Extensions;
using Serilog.Ui.Core.Interfaces;
using Serilog.Ui.ElasticSearchProvider.Extensions;
using Serilog.Ui.MongoDbProvider.Extensions;
using Serilog.Ui.MsSqlServerProvider.Extensions;
using Serilog.Ui.MySqlProvider.Extensions;
using Serilog.Ui.PostgreSqlProvider.Extensions;
using Serilog.Ui.RavenDbProvider.Extensions;
using Serilog.Ui.SqliteDataProvider.Extensions;
using Testcontainers.MariaDb;
using Testcontainers.MongoDb;
using Testcontainers.MsSql;
using Testcontainers.MySql;
using Testcontainers.PostgreSql;
using Testcontainers.RavenDb;

namespace WebApp;

/// <summary>
/// The providers that are enabled in appsettings.json. Each method below shows one of them: the Serilog sink that
/// writes the logs, and the Serilog UI provider that reads them from the same table.
/// </summary>
internal sealed class Providers : IAsyncDisposable
{
    private readonly List<IContainer> _containers = [];
    private readonly List<Provider> _enabled = [];

    private sealed record Provider(Action<LoggerConfiguration> Write, Action<ISerilogUiOptionsBuilder> Read);

    public static async Task<Providers> StartAsync(IConfiguration configuration)
    {
        var providers = new Providers();

        foreach (var section in configuration.GetSection("Providers").GetChildren().Where(p => p.GetValue<bool>("Enabled")))
        {
            var connectionString = section["ConnectionString"] is { Length: > 0 } value ? value : null;

            providers._enabled.Add(section.Key switch
            {
                "PostgreSql" => await providers.PostgreSql(connectionString),
                "SqlServer" => await providers.SqlServer(connectionString),
                "MySql" => await providers.MySql(connectionString),
                "MariaDb" => await providers.MariaDb(connectionString),
                "Sqlite" => Sqlite(connectionString),
                "MongoDb" => await providers.MongoDb(connectionString),
                "Elasticsearch" => await providers.Elasticsearch(connectionString),
                "RavenDb" => await providers.RavenDb(connectionString),
                _ => throw new InvalidOperationException($"Unknown provider in appsettings.json: {section.Key}")
            });
        }

        return providers._enabled.Count > 0
            ? providers
            : throw new InvalidOperationException("Enable at least one provider in appsettings.json.");
    }

    public void WriteLogs(LoggerConfiguration logger) => _enabled.ForEach(provider => provider.Write(logger));

    public void ReadLogs(ISerilogUiOptionsBuilder options) => _enabled.ForEach(provider => provider.Read(options));

    private async Task<Provider> PostgreSql(string? connectionString)
    {
        connectionString ??= (await StartAsync(new PostgreSqlBuilder("postgres:17").Build())).GetConnectionString();

        // More options. Most of them work for the other providers too:
        // options.UseNpgSql(db => db
        //     .WithConnectionString(connectionString)
        //     .WithTable("logs")
        //     .WithSchema("public")
        //     .WithCustomProviderName("Shop")); // the name in the menu
        //
        // Extra columns: ShopLogModel derives from PostgresLogModel, with a property for each column that you added to
        // the table. See docs/extending.md.
        // options.UseNpgSql<ShopLogModel>(db => db.WithConnectionString(connectionString).WithTable("logs"));

        return new Provider(
            logger => logger.WriteTo.PostgreSQL(connectionString, "logs", (Dictionary<string, ColumnWriterBase>?)null,
                needAutoCreateTable: true),
            options => options.UseNpgSql(db => db.WithConnectionString(connectionString).WithTable("logs")));
    }

    private async Task<Provider> SqlServer(string? connectionString)
    {
        connectionString ??= (await StartAsync(
            new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-CU14-ubuntu-22.04").Build())).GetConnectionString();

        return new Provider(
            logger => logger.WriteTo.MSSqlServer(connectionString,
                new MSSqlServerSinkOptions { TableName = "Logs", AutoCreateSqlTable = true }),
            options => options.UseSqlServer(db => db.WithConnectionString(connectionString).WithTable("Logs")));
    }

    private async Task<Provider> MySql(string? connectionString)
    {
        connectionString ??= (await StartAsync(new MySqlBuilder("mysql:8.0").Build())).GetConnectionString();

        return new Provider(
            logger => logger.WriteTo.MySQL(connectionString, "Logs", storeTimestampInUtc: true, batchSize: 1),
            options => options.UseMySqlServer(db => db.WithConnectionString(connectionString).WithTable("Logs")));
    }

    private async Task<Provider> MariaDb(string? connectionString)
    {
        connectionString ??= (await StartAsync(new MariaDbBuilder("mariadb:10.10").Build())).GetConnectionString();

        return new Provider(
            logger => logger.WriteTo.MariaDB(connectionString, tableName: "Logs", autoCreateTable: true,
                options: new MariaDBSinkOptions { TimestampInUtc = true }),
            options => options.UseMariaDbServer(db => db.WithConnectionString(connectionString).WithTable("Logs")));
    }

    private static Provider Sqlite(string? connectionString)
    {
        connectionString ??= $"Data Source={Path.Combine(AppContext.BaseDirectory, "logs.db")}";
        // the sink needs the path of the file, and the provider a connection string
        var path = new SqliteConnectionStringBuilder(connectionString).DataSource;

        return new Provider(
            logger => logger.WriteTo.SQLite(path, "Logs", storeTimestampInUtc: true, batchSize: 1),
            options => options.UseSqliteServer(db => db.WithConnectionString(connectionString).WithTable("Logs")));
    }

    private async Task<Provider> MongoDb(string? connectionString)
    {
        connectionString ??= new MongoUrlBuilder((await StartAsync(new MongoDbBuilder("mongo:8.0").Build())).GetConnectionString())
        {
            DatabaseName = "logs",
            AuthenticationSource = "admin"
        }.ToString();

        return new Provider(
            logger => logger.WriteTo.MongoDBBson(connectionString, "logs"),
            options => options.UseMongoDb(db => db.WithConnectionString(connectionString).WithCollectionName("logs")));
    }

    private async Task<Provider> Elasticsearch(string? address)
    {
        address ??= await StartElasticsearchAsync();

        return new Provider(
            logger => logger.WriteTo.Elasticsearch(new ElasticsearchSinkOptions(new Uri(address))
            {
                IndexFormat = "logs",
                AutoRegisterTemplate = true,
                AutoRegisterTemplateVersion = AutoRegisterTemplateVersion.ESv7
            }),
            options => options.UseElasticSearchDb(db => db.WithEndpoint(new Uri(address)).WithIndex("logs")));
    }

    private async Task<Provider> RavenDb(string? address)
    {
        var isNew = address is null;
        address ??= (await StartAsync(new RavenDbBuilder("ravendb/ravendb:7.0-ubuntu-latest").Build())).GetConnectionString();

        var store = new DocumentStore { Urls = [address], Database = "logs" }.Initialize();
        if (isNew) await store.Maintenance.Server.SendAsync(new CreateDatabaseOperation(new DatabaseRecord("logs")));

        return new Provider(
            logger => logger.WriteTo.RavenDB(store),
            options => options.UseRavenDb(db => db.WithDocumentStore(store)));
    }

    private async Task<TContainer> StartAsync<TContainer>(TContainer container) where TContainer : IContainer
    {
        _containers.Add(container);
        await container.StartAsync();

        return container;
    }

    private async Task<string> StartElasticsearchAsync()
    {
        var container = await StartAsync(new ContainerBuilder("elasticsearch:7.17.28")
            .WithEnvironment("discovery.type", "single-node")
            .WithEnvironment("xpack.security.enabled", "false")
            .WithEnvironment("ES_JAVA_OPTS", "-Xms512m -Xmx512m")
            .WithPortBinding(9200, assignRandomHostPort: true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(http => http.ForPort(9200)))
            .Build());

        return $"http://{container.Hostname}:{container.GetMappedPublicPort(9200)}";
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var container in _containers) await container.DisposeAsync();
    }
}
