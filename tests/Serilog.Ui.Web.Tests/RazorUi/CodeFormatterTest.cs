using System.Linq;
using FluentAssertions;
using Serilog.Ui.Web.RazorUi;
using Xunit;

namespace Serilog.Ui.Web.Tests.RazorUi;

[Trait("Ui-RazorUi", "Web")]
public class CodeFormatterTest
{
    private static string Text(CodeContent content) =>
        string.Concat(content.Tokens.Select(t => t.Text)).Replace("\r\n", "\n");

    private static string Format(string content, CodeKind kind)
    {
        var result = CodeFormatter.Format(content, kind);
        result.Kind.Should().Be(kind);

        return Text(result);
    }

    [Fact]
    public void Json_is_indented_by_four_spaces()
    {
        Format("{\"a\":1}", CodeKind.Json).Should().Be("{\n    \"a\": 1\n}");
        Format("{\"a\":[1,{}],\"b\":[]}", CodeKind.Json)
            .Should().Be("{\n    \"a\": [\n        1,\n        {}\n    ],\n    \"b\": []\n}");
    }

    [Fact]
    public void Json_keeps_unicode_and_number_text()
    {
        Format("{\"n\":1.10,\"s\":\"é<b>\"}", CodeKind.Json).Should().Contain("1.10").And.Contain("é<b>");
        Format("[1e400,\"😀\u3000\u00a0\",\"\\ud83d\\ude00\"]", CodeKind.Json)
            .Should().Contain("1e400").And.Contain("\"😀\u3000\u00a0\"").And.Contain("\"😀\"");
    }

    [Fact]
    public void Json_keeps_duplicate_keys_and_escapes_what_json_requires()
    {
        Format("{\"a\":1,\"a\":2}", CodeKind.Json).Should().Be("{\n    \"a\": 1,\n    \"a\": 2\n}");
        Format("{\"\\\"\":\"\\\\ \\n \\t \\u0001 \\u2028\"}", CodeKind.Json)
            .Should().Be("{\n    \"\\\"\": \"\\\\ \\n \\t \\u0001 \\u2028\"\n}");
    }

    [Fact]
    public void Json_tokens_are_typed()
    {
        var tokens = CodeFormatter.Format("{\"a\":\"x\",\"b\":1,\"c\":true,\"d\":null}", CodeKind.Json).Tokens;

        tokens.Should()
            .Contain(new CodeToken("\"a\"", CodeTokenType.Name))
            .And.Contain(new CodeToken("\"x\"", CodeTokenType.String))
            .And.Contain(new CodeToken("1", CodeTokenType.Number))
            .And.Contain(new CodeToken("true", CodeTokenType.Keyword))
            .And.Contain(new CodeToken("null", CodeTokenType.Keyword));
    }

    [Fact]
    public void Xml_is_indented()
    {
        Format("<a><b>1</b></a>", CodeKind.Xml).Should().Be("<a>\n    <b>1</b>\n</a>");
        Format("<a>\n  <b/>\n  <c></c>\n</a>", CodeKind.Xml).Should().Be("<a>\n    <b />\n    <c></c>\n</a>");
    }

    [Fact]
    public void Xml_keeps_declaration_attributes_prefixes_comments_and_cdata()
    {
        const string xml = "<?xml version=\"1.0\"?><?p i?><!-- c --><x:a xmlns:x=\"u\" xmlns:y=\"u\" k=\"&quot;&lt;&amp;&#xA;\">" +
                           "<y:b><![CDATA[<&>]]></y:b></x:a>";

        Format(xml, CodeKind.Xml).Should().Be(
            "<?xml version=\"1.0\"?>\n<?p i?>\n<!-- c -->\n<x:a xmlns:x=\"u\" xmlns:y=\"u\" k=\"&quot;&lt;&amp;&#xA;\">\n" +
            "    <y:b><![CDATA[<&>]]></y:b>\n</x:a>");
    }

    [Theory]
    [InlineData("<a>x <b>y</b> z &amp; &lt; &gt; &#xD;</a>")]
    [InlineData("<a><b>1</b> <c>2</c></a>")]
    [InlineData("<a> </a>")]
    [InlineData("<a xml:space=\"preserve\">\n<b />\n</a>")]
    public void Xml_with_significant_whitespace_or_text_is_not_reindented(string xml)
    {
        Format(xml, CodeKind.Xml).Should().Be(xml);
    }

    [Theory]
    [InlineData("{oops", CodeKind.Json)]
    [InlineData("{\"a\":1} x", CodeKind.Json)]
    [InlineData("\"\\ud800\"", CodeKind.Json)]
    [InlineData("", CodeKind.Json)]
    [InlineData("<a>", CodeKind.Xml)]
    [InlineData("<a/><b/>", CodeKind.Xml)]
    [InlineData("", CodeKind.Xml)]
    [InlineData("{\"a\":1}", CodeKind.Plain)]
    public void Invalid_content_is_plain(string content, CodeKind kind)
    {
        ShouldBePlain(content, kind);
    }

    [Fact]
    public void Deep_json_is_plain()
    {
        ShouldBePlain(new string('[', 10_000) + new string(']', 10_000), CodeKind.Json);
    }

    [Fact]
    public void Deep_xml_is_plain()
    {
        var xml = string.Concat(Enumerable.Repeat("<a>", 10_000)) + string.Concat(Enumerable.Repeat("</a>", 10_000));

        ShouldBePlain(xml, CodeKind.Xml);
    }

    [Fact]
    public void Xml_with_dtd_is_plain()
    {
        ShouldBePlain("<!DOCTYPE a [<!ENTITY x \"boom\">]><a>&x;</a>", CodeKind.Xml);
    }

    [Theory]
    [InlineData("\"", "\"", CodeKind.Json)]
    [InlineData("<a>", "</a>", CodeKind.Xml)]
    public void Input_over_the_size_limit_is_plain(string start, string end, CodeKind kind)
    {
        var atLimit = start + new string('a', 200_000 - start.Length - end.Length) + end;

        CodeFormatter.Format(atLimit, kind).Kind.Should().Be(kind);
        ShouldBePlain(start + new string('a', 200_001 - start.Length - end.Length) + end, kind);
    }

    [Fact]
    public void Json_whose_indentation_passes_the_output_limit_is_plain()
    {
        var json = new string('[', 63) + string.Join(",", Enumerable.Repeat("1", 5_000)) + new string(']', 63);

        ShouldBePlain(json, CodeKind.Json);
    }

    [Fact]
    public void Xml_whose_indentation_passes_the_output_limit_is_plain()
    {
        var xml = Nested("<a>", "</a>", 63, string.Concat(Enumerable.Repeat("<b/>", 5_000)));

        ShouldBePlain(xml, CodeKind.Xml);
    }

    [Theory]
    [InlineData(CodeKind.Json)]
    [InlineData(CodeKind.Xml)]
    public void Content_with_too_many_parts_is_plain(CodeKind kind)
    {
        // far below the limits for characters
        var content = kind == CodeKind.Json
            ? $"[{string.Join(",", Enumerable.Repeat("1", 20_000))}]"
            : $"<a>{string.Concat(Enumerable.Repeat("<b/>", 20_000))}</a>";

        ShouldBePlain(content, kind);
    }

    [Fact]
    public void Content_spends_the_budget_until_it_no_longer_fits()
    {
        // 5 tokens and 13 characters formatted
        const string json = "[12345]";
        var budget = new FormatBudget(characters: 30, tokens: 100);

        CodeFormatter.Format(json, CodeKind.Json, budget).Kind.Should().Be(CodeKind.Json);
        (budget.Characters, budget.Tokens).Should().Be((17, 95));
        CodeFormatter.Format(json, CodeKind.Json, budget).Kind.Should().Be(CodeKind.Json);
        var plain = CodeFormatter.Format(json, CodeKind.Json, budget);

        plain.Kind.Should().Be(CodeKind.Plain);
        plain.IsJson.Should().BeTrue();
        plain.Tokens.Should().Equal(new CodeToken(json, CodeTokenType.Text));
        // what does not fit costs nothing: something smaller still can
        (budget.Characters, budget.Tokens).Should().Be((4, 90));
        CodeFormatter.Format("[]", CodeKind.Json, budget).Kind.Should().Be(CodeKind.Json);
    }

    [Fact]
    public void Json_is_formatted_up_to_the_depth_limit()
    {
        Format(Nested("[", "]", 64, ""), CodeKind.Json).Should().Contain("\n");
        ShouldBePlain(Nested("[", "]", 65, ""), CodeKind.Json);
    }

    [Fact]
    public void Xml_is_formatted_up_to_the_depth_limit()
    {
        Format(Nested("<a>", "</a>", 64, ""), CodeKind.Xml).Should().Contain("\n");
        ShouldBePlain(Nested("<a>", "</a>", 65, ""), CodeKind.Xml);
    }

    private static string Nested(string open, string close, int depth, string content) =>
        string.Concat(Enumerable.Repeat(open, depth)) + content + string.Concat(Enumerable.Repeat(close, depth));

    private static void ShouldBePlain(string content, CodeKind kind)
    {
        var result = CodeFormatter.Format(content, kind);

        result.Kind.Should().Be(CodeKind.Plain);
        result.Tokens.Should().Equal(new CodeToken(content, CodeTokenType.Text));
    }
}
