using Serilog.Ui.Web.Models;
using System.Diagnostics.CodeAnalysis;

namespace Serilog.Ui.Web.RazorUi.Components;

/// <summary>
/// What the page shell shows. It must never carry log data, provider names or counts.
/// </summary>
/// <param name="BasePath">URL path of the dashboard, without a trailing slash.</param>
/// <param name="AuthType">The authentication the browser code has to perform.</param>
/// <param name="BlockHomeAccess">Whether the authorization filters rejected the page request.</param>
/// <param name="ShowBrand">Whether the serilog-ui brand link is shown.</param>
/// <param name="HomeUrl">URL of the home link.</param>
/// <param name="HeadContent">Raw HTML from the host developer, placed in the head.</param>
/// <param name="BodyContent">Raw HTML from the host developer, placed at the end of the body.</param>
/// <param name="AssetVersion">URL-encoded value that busts the browser cache of the assets.</param>
[Experimental("SERILOGUI001")]
public sealed record ShellModel(
    string BasePath,
    AuthenticationType AuthType,
    bool BlockHomeAccess,
    bool ShowBrand,
    string HomeUrl,
    string HeadContent,
    string BodyContent,
    string AssetVersion);
