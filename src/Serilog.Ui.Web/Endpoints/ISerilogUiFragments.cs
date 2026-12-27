namespace Serilog.Ui.Web.Endpoints;

/// <summary>
/// The HTML fragments of the Razor UI that carry log data.
/// </summary>
internal interface ISerilogUiFragments : ISerilogUiOptionsSetter
{
    Task GetFiltersAsync();

    Task GetLogsAsync();
}
