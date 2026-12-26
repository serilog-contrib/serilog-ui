using System.Net.Http.Headers;
using Microsoft.Extensions.Hosting;
using Serilog.Ui.Core.Interfaces;
using Serilog.Ui.Web.Extensions;

namespace Serilog.Ui.Web.Authorization.Filters;

internal class BasicAuthenticationFilter(
    IHttpContextAccessor httpContextAccessor,
    IBasicAuthenticationService basicAuthenticationService,
    IHostEnvironment? environment = null)
    : IUiAsyncAuthorizationFilter
{
    private const string AuthenticationScheme = "Basic";
    private readonly HttpContext _httpContext = Guard.Against.Null(httpContextAccessor.HttpContext);

    public async Task<bool> AuthorizeAsync()
    {
        StringValues header = _httpContext.Request.Headers.Authorization;

        if (AuthenticationHeaderValue.TryParse(header, out var authValues) && IsBasicAuthentication(authValues))
        {
            return await basicAuthenticationService.CanAccessAsync(authValues);
        }

        // without basic credentials, only local requests in development are accepted
        return environment?.IsDevelopment() == true && _httpContext.Request.IsLocal();
    }

    private static bool IsBasicAuthentication(AuthenticationHeaderValue authValues)
    {
        return AuthenticationScheme.Equals(authValues.Scheme, StringComparison.OrdinalIgnoreCase);
    }
}