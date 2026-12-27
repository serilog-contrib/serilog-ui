using Serilog.Ui.Core.Models.Options;
using Serilog.Ui.Core.QueryBuilder.Sql;
using Serilog.Ui.SqliteDataProvider.Models;

namespace Serilog.Ui.SqliteDataProvider.Extensions;

// "main" is the schema name that SQLite gives a database file. It is only used in the name of the source.
public class SqliteDbOptions() : RelationalDbOptions("main")
{
    public SinkColumnNames ColumnNames { get; } = new SqliteSinkColumnNames();
}
