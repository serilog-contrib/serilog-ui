using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Serilog.Ui.Web.Tests.RazorUi;

internal static class ComponentRenderer
{
    /// <summary>
    /// Renders a component to HTML; the properties of <paramref name="parameters"/> are its parameters.
    /// </summary>
    public static async Task<string> RenderAsync<T>(object parameters) where T : IComponent
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);
        var values = parameters.GetType().GetProperties()
            .ToDictionary(p => p.Name, p => (object?)p.GetValue(parameters));

        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<T>(ParameterView.FromDictionary(values));
            return output.ToHtmlString();
        });
    }
}
