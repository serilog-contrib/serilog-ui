using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using FluentAssertions;
using Serilog.Ui.Web.Models;
using Xunit;

namespace Serilog.Ui.Web.Tests.RazorUi;

[Trait("Ui-RazorUi", "Web")]
public class PublicApiTest
{
    [Fact]
    public void Every_public_type_of_the_razor_ui_is_experimental()
    {
        // the Razor compiler makes components public, and with them the types of their parameters
        var types = typeof(UiOptions).Assembly.GetExportedTypes()
            .Where(type => type.Namespace!.StartsWith("Serilog.Ui.Web.RazorUi"))
            .ToList();

        types.Should().NotBeEmpty();
        types.Where(type => type.GetCustomAttribute<ExperimentalAttribute>()?.DiagnosticId != "SERILOGUI001")
            .Should().BeEmpty();
    }
}
