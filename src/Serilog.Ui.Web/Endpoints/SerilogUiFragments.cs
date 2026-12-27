using Microsoft.Extensions.Hosting;
using Serilog.Ui.Core;
using Serilog.Ui.Core.Models;
using Serilog.Ui.Web.Extensions;
using Serilog.Ui.Web.Models;
using Serilog.Ui.Web.RazorUi;
using Serilog.Ui.Web.RazorUi.Components;

namespace Serilog.Ui.Web.Endpoints;

internal class SerilogUiFragments(
    IHttpContextAccessor httpContextAccessor,
    ILogger<SerilogUiFragments> logger,
    IEnumerable<IDataProvider> dataProviders,
    IHostEnvironment? environment = null
    ) : ISerilogUiFragments
{
    private readonly HttpContext _httpContext = Guard.Against.Null(httpContextAccessor.HttpContext);

    public UiOptions? Options { get; private set; }

    public void SetOptions(UiOptions options)
    {
        Options = options;
    }

    public Task GetFiltersAsync() => RespondAsync(() =>
    {
        UiOptions options = Guard.Against.Null(Options);
        IReadOnlyList<string> tables = Keys(CreateProvider());
        string action = $"{UiPaths.GetBasePath(_httpContext.Request, options)}/ui/filters";

        return ComponentResponse.WriteAsync<Filters>(_httpContext, new { Action = action, Tables = tables });
    });

    public Task GetLogsAsync() => RespondAsync(async () =>
    {
        UiOptions options = Guard.Against.Null(Options);
        AggregateDataProvider? provider = CreateProvider();
        LogPageQuery query = LogPageQuery.Parse(_httpContext.Request.Query, Keys(provider), options.DisabledSortOnKeys);

        if (query.HasInvalidDateRange)
        {
            await WriteErrorAsync((int)HttpStatusCode.BadRequest, "Start date cannot be greater than end date");
            return;
        }

        IEnumerable<LogModel> logs = [];
        int total = 0;
        if (provider is not null)
        {
            provider.SwitchToProvider(query.Table);
            (logs, total) = await provider.FetchDataAsync(query.ToFetchLogsQuery(DateTime.UtcNow), _httpContext.RequestAborted);
        }

        // everything is loaded before the response starts, so a failure can still set the status code
        LogTableModel model = LogTableModelBuilder.Build(logs, total, query, options);
        _httpContext.RequestAborted.ThrowIfCancellationRequested();

        await ComponentResponse.WriteAsync<LogTable>(_httpContext,
            new { Model = model, BasePath = UiPaths.GetBasePath(_httpContext.Request, options) });
    });

    // the aggregate provider can't be empty
    private AggregateDataProvider? CreateProvider() => dataProviders.Any() ? new AggregateDataProvider(dataProviders) : null;

    private static string[] Keys(AggregateDataProvider? provider) => provider?.Keys.ToArray() ?? [];

    private async Task RespondAsync(Func<Task> respond)
    {
        try
        {
            await respond();
        }
        // the client has left: there is nobody to answer, and whatever failed because of it is not an error
        catch (Exception) when (_httpContext.RequestAborted.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (!_httpContext.Response.HasStarted)
        {
            logger.LogError(ex, "{Message}", ex.Message);

            // a proxy on the same machine makes every request look local, so that alone is not enough
            bool includeDetails = environment?.IsDevelopment() == true && _httpContext.Request.IsLocal();
            await WriteErrorAsync(
                (int)HttpStatusCode.InternalServerError,
                "An error occurred",
                includeDetails ? ex.Message : null,
                includeDetails ? ex.ToString() : null);
        }
    }

    private Task WriteErrorAsync(int statusCode, string title, string? message = null, string? details = null) =>
        ComponentResponse.WriteAsync<ErrorPanel>(
            _httpContext,
            new { Title = title, Message = message, Details = details, TraceId = _httpContext.TraceIdentifier },
            statusCode);
}
