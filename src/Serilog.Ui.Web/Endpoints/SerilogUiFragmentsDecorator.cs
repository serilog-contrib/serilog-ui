using Serilog.Ui.Web.Authorization;
using Serilog.Ui.Web.Models;

namespace Serilog.Ui.Web.Endpoints;

internal class SerilogUiFragmentsDecorator(
    IHttpContextAccessor httpContextAccessor,
    ISerilogUiFragments decoratedService,
    IAuthorizationFilterService authFilterService
    ) : ISerilogUiFragments
{
    private readonly HttpContext _httpContext = Guard.Against.Null(httpContextAccessor.HttpContext);

    public UiOptions? Options { get; private set; }

    public void SetOptions(UiOptions options)
    {
        Options = options;
        decoratedService.SetOptions(options);
    }

    public Task GetFiltersAsync()
    {
        return authFilterService.CheckAccessAsync(decoratedService.GetFiltersAsync, OnAccessFailure);
    }

    public Task GetLogsAsync()
    {
        return authFilterService.CheckAccessAsync(decoratedService.GetLogsAsync, OnAccessFailure);
    }

    // the service has set the 403; the body stays empty
    private Task OnAccessFailure()
    {
        _httpContext.Response.Headers.CacheControl = "no-store";

        return Task.CompletedTask;
    }
}
