using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using Serilog.Ui.Web.RazorUi;
using Serilog.Ui.Web.RazorUi.Components;
using Xunit;

namespace Serilog.Ui.Web.Tests.RazorUi;

[Trait("Ui-RazorUi", "Web")]
public class CodeBlockTest
{
    [Theory]
    [InlineData(CodeKind.Plain)]
    [InlineData(CodeKind.Json)]
    [InlineData(CodeKind.Xml)]
    public async Task CodeBlock_encodes_content(CodeKind kind)
    {
        // valid for its kind, so that the formatter tokenizes it
        var input = kind switch
        {
            CodeKind.Json => "[\"<img src=x onerror=alert(1)>\"]",
            CodeKind.Xml => "<a><![CDATA[<img src=x onerror=alert(1)>]]></a>",
            _ => "<img src=x onerror=alert(1)>"
        };
        var content = CodeFormatter.Format(input, kind);
        content.Kind.Should().Be(kind);

        var html = await ComponentRenderer.RenderAsync<CodeBlock>(new { Content = content, Label = "Request" });

        html.Should().Contain("&lt;img").And.NotContain("<img");
    }

    [Fact]
    public async Task CodeBlock_text_is_exactly_the_tokens()
    {
        var content = CodeFormatter.Format("{\"a\":[1,\"é\"]}", CodeKind.Json);

        var html = await ComponentRenderer.RenderAsync<CodeBlock>(new { Content = content, Label = "Request" });

        html.Should().StartWith("<pre data-copy-source tabindex=\"0\" role=\"group\" aria-label=\"Request\"><span class=\"tok-punctuation\">")
            .And.EndWith("</span></pre>")
            .And.Contain("<span class=\"tok-name\">");
        WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]*>", ""))
            .Should().Be(string.Concat(content.Tokens.Select(t => t.Text)));
    }
}
