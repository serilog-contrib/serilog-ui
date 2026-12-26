using Serilog.Ui.Web.Endpoints;
using Serilog.Ui.Web.Models;

namespace Serilog.Ui.Web.RazorUi;

internal static class UiPaths
{
    /// <summary>
    /// The URL path of the dashboard as the browser sees it, without a trailing slash, e.g. "/logs/serilog-ui".
    /// A configured server sub-path wins over <see cref="HttpRequest.PathBase"/>; they are not concatenated.
    /// </summary>
    public static string GetBasePath(HttpRequest request, UiOptions options)
    {
        var pathBase = string.IsNullOrWhiteSpace(options.ServerSubPath) ? request.PathBase : PathString.Empty;
        // a second leading slash would make the URL protocol-relative
        var prefix = SerilogUiAppRoutes.ConstructRoutesPrefix(options).TrimStart('/');

        return pathBase.Add($"/{prefix}").ToUriComponent();
    }
}
