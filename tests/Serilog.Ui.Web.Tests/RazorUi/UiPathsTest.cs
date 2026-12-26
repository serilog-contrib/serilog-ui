using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Serilog.Ui.Core.Models.Options;
using Serilog.Ui.Web.Models;
using Serilog.Ui.Web.RazorUi;
using Xunit;

namespace Serilog.Ui.Web.Tests.RazorUi;

[Trait("Ui-RazorUi", "Web")]
public class UiPathsTest
{
    [Theory] // server sub-path wins, as in the current UI; otherwise PathBase is used
    [InlineData("", "", "/serilog-ui")]
    [InlineData("/base", "", "/base/serilog-ui")]
    [InlineData("", "logs/", "/logs/serilog-ui")]
    [InlineData("/base", "/logs", "/logs/serilog-ui")]
    public void GetBasePath_returns_expected(string pathBase, string subPath, string expected)
    {
        var request = new DefaultHttpContext().Request;
        request.PathBase = new PathString(pathBase);
        var options = new UiOptions(new ProvidersOptions()).WithServerSubPath(subPath);

        UiPaths.GetBasePath(request, options).Should().Be(expected);
    }
}
