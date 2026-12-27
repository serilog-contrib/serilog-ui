using System.Linq;
using FluentAssertions;
using Serilog.Ui.Web.RazorUi;
using Xunit;

namespace Serilog.Ui.Web.Tests.RazorUi;

[Trait("Ui-RazorUi", "Web")]
public class TextHighlighterTest
{
    [Theory]
    [InlineData("Order orders", "order", "[Order]| |[order]|s")]
    [InlineData("the order", "ORDER", "the |[order]")]
    [InlineData("aaa", "aa", "[aa]|a")]
    // characters with a meaning in a regular expression
    [InlineData("a.c abc a.c", "a.c", "[a.c]| abc |[a.c]")]
    [InlineData("f(x) [y]*", "[y]*", "f(x) |[[y]*]")]
    [InlineData("nothing here", "order", "nothing here")]
    [InlineData("order", null, "order")]
    [InlineData("order", "", "order")]
    [InlineData("", "order", "")]
    public void Split_highlights_every_match_and_keeps_the_text(string text, string? search, string expected)
    {
        var parts = TextHighlighter.Split(text, search);

        string.Join('|', parts.Select(part => part.Match ? $"[{part.Text}]" : part.Text)).Should().Be(expected);
        string.Concat(parts.Select(part => part.Text)).Should().Be(text);
    }

    [Fact]
    public void Split_highlights_a_limited_number_of_matches_and_keeps_the_text()
    {
        var text = new string('a', 1_000);

        var parts = TextHighlighter.Split(text, "a");

        parts.Count(part => part.Match).Should().Be(100);
        string.Concat(parts.Select(part => part.Text)).Should().Be(text);
    }

    [Fact]
    public void Split_highlights_only_the_start_of_a_long_text()
    {
        var text = $"order {new string('-', 1_989)}order{new string('-', 5_000)}order";

        var parts = TextHighlighter.Split(text, "order");

        parts.Select(part => (part.Text.Length, part.Match)).Should()
            .Equal((5, true), (1_990, false), (5, true), (5_005, false));
        TextHighlighter.Split($"-{text}", "order").Count(part => part.Match).Should().Be(1);
        string.Concat(parts.Select(part => part.Text)).Should().Be(text);
    }
}
