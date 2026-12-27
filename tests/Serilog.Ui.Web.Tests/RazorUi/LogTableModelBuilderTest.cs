using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Ui.Core.Attributes;
using Serilog.Ui.Core.Models;
using Serilog.Ui.Core.Models.Options;
using Serilog.Ui.Core.OptionsBuilder;
using Serilog.Ui.Web.Endpoints;
using Serilog.Ui.Web.Models;
using Serilog.Ui.Web.RazorUi;
using Xunit;
using static Serilog.Ui.Core.Models.SearchOptions;

namespace Serilog.Ui.Web.Tests.RazorUi;

[Trait("Ui-RazorUi", "Web")]
public class LogTableModelBuilderTest
{
    private static readonly LogPageQuery Query =
        new("a", null, null, null, null, 1, 10, SortProperty.Timestamp, SortDirection.Desc);

    private static UiOptions Options(Action<SerilogUiOptionsBuilder> configure = null)
    {
        var services = new ServiceCollection();
        var builder = new SerilogUiOptionsBuilder(services);
        configure?.Invoke(builder);
        builder.RegisterProviderServices();

        return new UiOptions(services.BuildServiceProvider().GetRequiredService<ProvidersOptions>());
    }

    private static LogRowModel Row(LogModel log, UiOptions options = null) =>
        LogTableModelBuilder.Build([log], 1, Query, options ?? Options()).Rows.Single();

    private static IReadOnlyList<LogRowModel> Rows(IEnumerable<LogModel> logs, UiOptions? options = null) =>
        LogTableModelBuilder.Build(logs, 100, Query, options ?? Options()).Rows;

    private static string Text(CodeContent content) => string.Concat(content.Tokens.Select(t => t.Text));

    [Theory]
    [InlineData(101, 11)]
    [InlineData(100, 10)]
    [InlineData(0, 1)]
    [InlineData(int.MaxValue, 214748365)]
    public void Total_pages_rounds_up_and_is_at_least_one(int total, int expected)
    {
        var table = LogTableModelBuilder.Build([], total, Query, Options());

        table.Total.Should().Be(total);
        table.TotalPages.Should().Be(expected);
    }

    [Fact]
    public void Table_flags_follow_the_options()
    {
        var plain = LogTableModelBuilder.Build([], 0, Query, Options());
        plain.Query.Should().Be(Query);
        plain.SortDisabled.Should().BeFalse();
        plain.ExpandDropdowns.Should().BeFalse();

        var options = Options(b => b.RegisterDisabledSortForProviderKey("a")).WithExpandedDropdownsByDefault();
        var configured = LogTableModelBuilder.Build([], 0, Query, options);
        configured.SortDisabled.Should().BeTrue();
        configured.ExpandDropdowns.Should().BeTrue();
    }

    [Fact]
    public void Row_keeps_number_level_and_message()
    {
        var row = Row(new LogModel { Level = "Error", Message = "boom" }.SetRowNo(20, 2));

        row.RowNo.Should().Be(23);
        row.Level.Should().Be("Error");
        row.Message.Should().Be("boom");
    }

    [Fact]
    public void Timestamp_uses_round_trip_format()
    {
        var date = new DateTime(2026, 1, 2, 3, 4, 5);

        Row(new LogModel { Timestamp = DateTime.SpecifyKind(date, DateTimeKind.Utc) })
            .Timestamp.Should().Be("2026-01-02T03:04:05.0000000Z");
        Row(new LogModel { Timestamp = date }).Timestamp.Should().Be("2026-01-02T03:04:05.0000000");
    }

    [Fact]
    public void Exception_is_plain_for_registered_tables()
    {
        var options = Options(b => b.RegisterExceptionAsStringForProviderKey("a"));

        var exception = Row(new LogModel { Exception = "{\"a\":1}", PropertyType = "json" }, options).Exception!;

        exception.Kind.Should().Be(CodeKind.Plain);
        Text(exception).Should().Be("{\"a\":1}");
    }

    [Theory]
    [InlineData("json", "{\"a\":1}", CodeKind.Json)]
    [InlineData("Json", "{\"a\":1}", CodeKind.Json)]
    [InlineData("xml", "<a/>", CodeKind.Xml)]
    public void Exception_uses_property_type_otherwise(string propertyType, string content, CodeKind expected)
    {
        Row(new LogModel { Exception = content, PropertyType = propertyType }).Exception!.Kind.Should().Be(expected);
    }

    [Theory]
    [InlineData("xml", "System.Exception: boom\r\n   at A.B()", "System.Exception: boom")]
    [InlineData("json", "\n\n  boom\nmore", "boom")]
    // the first line of a document says nothing
    [InlineData("json", "{\n  \"error\": \"boom\"\n}", "{ \"error\": \"boom\" }")]
    [InlineData("xml", "<a>\n  <b/>\n</a>", "<a> <b/> </a>")]
    [InlineData("json", " \n ", null)]
    public void Exception_line_says_what_went_wrong(string propertyType, string exception, string expected)
    {
        Row(new LogModel { Exception = exception, PropertyType = propertyType }).ExceptionLine.Should().Be(expected);
    }

    [Theory]
    // as Serilog.Sinks.MongoDB writes it, and as our provider reads it
    [InlineData("""{ "_t" : "NotImplementedException", "HelpLink" : null, "HResult" : -2147467263, "Message" : "Not \"yet\".", "StackTrace" : null, "Data" : { } }""", "NotImplementedException: Not \"yet\".")]
    [InlineData("""{ "_t" : "MongoDB.Bson.BsonDocument, MongoDB.Bson", "_v" : { "_t" : "NotImplementedException", "Message" : "Not yet." } }""", "NotImplementedException: Not yet.")]
    [InlineData("""{ "_t" : ["Exception", "ShopException"], "Message" : "Not yet." }""", "ShopException: Not yet.")]
    // the names of a serialized .NET exception, alone or in the list of the Elasticsearch sink
    [InlineData("""{"ClassName":"System.IO.IOException","Message":"one\r\n  two"}""", "System.IO.IOException: one two")]
    [InlineData("""[{"Depth":0,"ClassName":"A.Outer","Message":"o"},{"Depth":1,"ClassName":"A.Inner","Message":"i"}]""", "A.Outer: o")]
    public void Exception_line_of_a_json_exception_is_its_class_and_message(string exception, string expected)
    {
        var row = Row(new LogModel { Exception = exception, PropertyType = "json" });

        row.ExceptionLine.Should().Be(expected);
        row.ExceptionSummary.Should().Be(expected);
        row.Exception!.Kind.Should().Be(CodeKind.Json);
    }

    [Theory]
    [InlineData("{\"Message\":\"m\"}")]
    [InlineData("{\"ClassName\":\"c\",\"Message\":null}")]
    [InlineData("{\"ClassName\":1,\"Message\":{}}")]
    [InlineData("{\"_v\":1}")]
    [InlineData("[]")]
    [InlineData("[1]")]
    [InlineData("{oops")]
    public void Exception_without_class_and_message_has_no_summary(string exception)
    {
        var row = Row(new LogModel { Exception = exception, PropertyType = "json" });

        row.ExceptionSummary.Should().BeNull();
        row.ExceptionLine.Should().NotBeNullOrEmpty();
    }

    [Theory]
    [InlineData("json", "{\n  \"error\": \"boom\",", "\n  \"items\": [", "1", "]\n}", "{ \"error\": \"boom\", \"items\": [1,1")]
    [InlineData("xml", "<a>\n  <b/>", "\n  ", "<c/>", "\n</a>", "<a> <b/> <c/>,<c/>")]
    public void Exception_line_of_a_document_that_is_not_formatted_joins_its_lines(
        string propertyType, string start, string middle, string item, string end, string expected)
    {
        var exception = start + middle + string.Join(',', Enumerable.Repeat(item, 30_000)) + end;

        var row = Row(new LogModel { Exception = exception, PropertyType = propertyType });

        row.Exception!.Kind.Should().Be(CodeKind.Plain);
        row.ExceptionLine.Should().StartWith(expected).And.HaveLength(500);
    }

    [Fact]
    public void Exception_line_is_cut()
    {
        Row(new LogModel { Exception = new string('x', 5000) }).ExceptionLine.Should().HaveLength(500);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Empty_exception_is_null(string exception)
    {
        Row(new LogModel { Exception = exception }).Exception.Should().BeNull();
    }

    [Fact]
    public void Properties_of_a_json_object_become_rows()
    {
        const string json = """
            {"OrderId":12345678901234567890,"Name":"é <b>","Paid":true,"Note":null,"Tags":["a",1],"Request":{"Path":"/"},"":""}
            """;

        var properties = Row(new LogModel { Properties = json, PropertyType = "json" }).Properties;

        properties.Select(p => (p.Name, p.Kind, p.Text, p.IsJson)).Should().Equal(
            ("OrderId", LogPropertyKind.Text, "12345678901234567890", true),
            ("Name", LogPropertyKind.Text, "é <b>", false),
            ("Paid", LogPropertyKind.Text, "true", true),
            ("Note", LogPropertyKind.Text, "null", true),
            ("Tags", LogPropertyKind.Code, "[\"a\",1]", true),
            ("Request", LogPropertyKind.Code, "{\"Path\":\"/\"}", true),
            ("", LogPropertyKind.Text, "", false));
        properties.Should().OnlyContain(p => !p.IsWholeContent);
        properties.Where(p => p.Code is not null).Should().HaveCount(2).And.OnlyContain(p => p.Code!.Kind == CodeKind.Json);
    }

    [Fact]
    public void Properties_of_the_serilog_xml_become_rows()
    {
        const string xml = """
            <properties>
              <property key="OrderId">4181</property>
              <property key="A &lt;b&gt;"> x &amp; y </property>
              <property key="Empty" />
              <property key="Request"><structure type="R"><property key="Path">/</property></structure></property>
              <property key="Tags"><sequence><item>a</item><item>b</item></sequence></property>
              <property key="Mixed">a<item>b</item></property>
            </properties>
            """;

        var properties = Row(new LogModel { Properties = xml, PropertyType = "xml" }).Properties;

        properties.Should().OnlyContain(p => !p.IsJson);
        properties.Select(p => (p.Name, p.Kind, p.Text)).Should().Equal(
            ("OrderId", LogPropertyKind.Text, "4181"),
            ("A <b>", LogPropertyKind.Text, " x & y "),
            ("Empty", LogPropertyKind.Text, ""),
            ("Request", LogPropertyKind.Code, "<structure type=\"R\"><property key=\"Path\">/</property></structure>"),
            ("Tags", LogPropertyKind.Code, "<sequence><item>a</item><item>b</item></sequence>"),
            ("Mixed", LogPropertyKind.Code, "<property key=\"Mixed\">a<item>b</item></property>"));
        properties.Where(p => p.Code is not null).Should().OnlyContain(p => p.Code!.Kind == CodeKind.Xml);
    }

    [Theory]
    [InlineData("json", "{}")]
    [InlineData("xml", "<properties />")]
    public void No_properties_are_no_rows(string propertyType, string content)
    {
        Row(new LogModel { Properties = content, PropertyType = propertyType }).Properties.Should().BeEmpty();
    }

    [Theory]
    [InlineData("json", "[1,2]", CodeKind.Json)]
    [InlineData("json", "not json", CodeKind.Plain)]
    // a half of a surrogate pair
    [InlineData("json", "{\"a\":\"\\ud800\"}", CodeKind.Plain)]
    [InlineData("xml", "{\"a\":1}", CodeKind.Plain)]
    [InlineData("xml", "<a><property key=\"b\">c</property></a>", CodeKind.Xml)]
    [InlineData("xml", "<properties><property>c</property></properties>", CodeKind.Xml)]
    [InlineData("xml", "<properties>text</properties>", CodeKind.Xml)]
    [InlineData("xml", "<!DOCTYPE a [<!ENTITY b \"c\">]><properties><property key=\"a\">&b;</property></properties>", CodeKind.Plain)]
    public void Other_properties_are_one_code_block(string propertyType, string content, CodeKind expected)
    {
        var property = Row(new LogModel { Properties = content, PropertyType = propertyType }).Properties.Single();

        property.Name.Should().Be("Properties");
        property.Kind.Should().Be(LogPropertyKind.Code);
        property.Text.Should().Be(content);
        property.Code!.Kind.Should().Be(expected);
        property.IsJson.Should().Be(expected == CodeKind.Json);
        property.IsWholeContent.Should().BeTrue();
    }

    [Theory]
    // too many, too long, nested too deep, and small values that grow a lot when they are indented
    [InlineData("json", "\"a\":1", 1001)]
    [InlineData("json", "\"some-long-property-name\":\"some-long-value\"", 6000)]
    [InlineData("xml", "deep", 0)]
    [InlineData("json", "indented", 0)]
    public void Properties_that_are_too_much_for_rows_are_one_code_block(string propertyType, string item, int count)
    {
        var content = item switch
        {
            "deep" => $"<properties>{string.Concat(Enumerable.Repeat("<property key=\"a\">", 9000))}",
            "indented" => $"{{{string.Join(',', Enumerable.Range(0, 300).Select(i => $"\"p{i}\":{new string('[', 50)}{string.Join(',', Enumerable.Repeat(1, 200))}{new string(']', 50)}"))}}}",
            _ => $"{{{string.Join(',', Enumerable.Repeat(item, count))}}}"
        };
        if (item == "deep") content += string.Concat(Enumerable.Repeat("</property>", 9000)) + "</properties>";

        var property = Row(new LogModel { Properties = content, PropertyType = propertyType }).Properties.Should().ContainSingle().Subject;

        property.Kind.Should().Be(LogPropertyKind.Code);
        // whatever is not formatted is there as it was
        if (property.Code!.Kind == CodeKind.Plain && property.Name == "Properties") Text(property.Code).Should().Be(content);
    }

    [Theory]
    [InlineData("System.TimeoutException: timed out\r\n   at Shop.Pay.Gateway.ChargeAsync(Int32 id) in C:\\a.cs:line 5",
        "Exception:System.TimeoutException", "Method:Gateway.ChargeAsync")]
    [InlineData("OrderException: no order\n ---> System.IO.IOException: a.b: c\n   at Main.<Run>b__0()",
        "Exception:OrderException", "Exception:System.IO.IOException", "Method:Main.<Run>b__0")]
    [InlineData("System.AggregateException: x\n ---> (Inner Exception #0) A.B`1: y\n   at C.D..ctor()",
        "Exception:System.AggregateException", "Exception:A.B`1", "Method:D..ctor")]
    [InlineData("just a text\nwith.dots: here")]
    public void Exception_types_and_methods_are_marked(string exception, params string[] expected)
    {
        var content = Row(new LogModel { Exception = exception }).Exception!;

        content.Kind.Should().Be(CodeKind.Plain);
        Text(content).Should().Be(exception);
        content.Tokens.Where(t => t.Type != CodeTokenType.Text).Select(t => $"{t.Type}:{t.Text}").Should().Equal(expected);
    }

    [Fact]
    public void A_normal_page_of_100_logs_is_formatted_completely()
    {
        var lines = string.Join(',', Enumerable.Range(0, 20)
            .Select(i => $"{{\"Sku\":\"SKU-{i}\",\"Quantity\":{i},\"Price\":9.99,\"InStock\":true,\"Note\":\"some text\"}}"));
        var properties = $"{{{string.Join(',', Enumerable.Range(0, 12).Select(i => $"\"Property{i}\":\"value {i}\""))},\"Lines\":[{lines}]}}";
        properties.Length.Should().BeInRange(1_500, 2_048);
        var exception = "System.TimeoutException: timed out" + string.Concat(Enumerable.Repeat("\r\n   at Shop.Orders.Repository.SaveAsync(Order order)", 40));

        var rows = Rows(Enumerable.Repeat(new LogModel { Properties = properties, PropertyType = "json", Exception = exception }, 100));

        rows.Should().HaveCount(100).And.OnlyContain(row =>
            row.Properties.Count == 13 && row.Properties[12].Code!.Kind == CodeKind.Json && row.Exception!.Tokens.Count > 80);
    }

    [Fact]
    public void All_logs_of_a_page_share_one_budget_and_keep_their_content()
    {
        var options = Options(b => b.RegisterColumnsInfo<TypedModel>("a"));
        var json = $"[{string.Join(",", Enumerable.Repeat("1", 5_000))}]";
        var exception = string.Concat(Enumerable.Repeat("   at A.B()\n", 5_000));
        var log = new TypedModel { Payload = json, Properties = $"{{\"small\":1,\"large\":{json}}}", PropertyType = "json", Exception = exception };

        var rows = Rows(Enumerable.Repeat(log, 100), options);

        rows[0].Exception!.Tokens.Count.Should().BeGreaterThan(1);
        rows[0].Columns.Single(p => p.Name == "Payload").Code!.Kind.Should().Be(CodeKind.Json);
        rows[0].Properties.Select(p => p.Name).Should().Equal("small", "large");
        var last = rows[^1];
        last.Exception!.Tokens.Should().Equal(new CodeToken(exception, CodeTokenType.Text));
        var column = last.Columns.Single(p => p.Name == "Payload");
        column.Code!.Tokens.Should().Equal(new CodeToken(json, CodeTokenType.Text));
        // it is still JSON when the properties are copied
        column.IsJson.Should().BeTrue();
        rows.Sum(row => row.Exception!.Tokens.Count + row.Columns.Concat(row.Properties).Sum(p => p.Code?.Tokens.Count ?? 0))
            .Should().BeLessThan(FormatBudget.PageTokens + 1_000);
    }

    [Fact]
    public void Property_rows_count_towards_the_budget()
    {
        var json = $"{{{string.Join(',', Enumerable.Range(0, 900).Select(i => $"\"p{i}\":{i}"))}}}";

        var rows = Rows(Enumerable.Repeat(new LogModel { Properties = json, PropertyType = "json" }, 100));

        rows[0].Properties.Should().HaveCount(900);
        rows[^1].Properties.Should().ContainSingle().Which.Code!.Tokens.Should().Equal(new CodeToken(json, CodeTokenType.Text));
    }

    [Fact]
    public void Removed_columns_are_omitted()
    {
        var options = Options(b => b.RegisterColumnsInfo<RemovedModel>("a"));
        var log = new RemovedModel { Exception = "boom", Properties = "{}" };

        var table = LogTableModelBuilder.Build([log], 1, Query, options);

        table.Rows.Single().Exception.Should().BeNull();
        table.Rows.Single().ExceptionLine.Should().BeNull();
        table.Rows.Single().Columns.Should().BeEmpty();
        table.Rows.Single().Properties.Should().BeEmpty();
    }

    [Fact]
    public void Additional_columns_are_typed_and_ordered()
    {
        var options = Options(b => b.RegisterColumnsInfo<TypedModel>("a"));
        var log = new TypedModel
        {
            Payload = "{\"a\":1}",
            Flag = true,
            Created = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            Updated = new DateTime(2026, 1, 3, 3, 4, 5, DateTimeKind.Utc),
            Offset = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(2)),
            Ratio = 1.5,
            Name = "n",
            Secret = "hidden"
        };

        var properties = Row(log, options).Columns;

        properties.Select(p => (p.Name, p.Kind, p.Text, p.IsJson)).Should().Equal(
            ("Flag", LogPropertyKind.Boolean, "true", true),
            ("Created", LogPropertyKind.DateTime, "2026-01-02T03:04:05.0000000Z", false),
            ("Updated", LogPropertyKind.DateTime, "2026-01-03T03:04:05.0000000Z", false),
            ("Offset", LogPropertyKind.DateTime, "2026-01-02T03:04:05.0000000+02:00", false),
            ("Ratio", LogPropertyKind.Text, "1.5", true),
            ("Name", LogPropertyKind.Text, "n", false),
            ("Payload", LogPropertyKind.Code, "{\"a\":1}", true));
        properties.Where(p => p.Kind == LogPropertyKind.Code).Should().OnlyContain(p => p.Code!.Kind == CodeKind.Json);
        properties.Where(p => p.Kind != LogPropertyKind.Code).Should().OnlyContain(p => p.Code == null);
    }

    [Theory]
    [InlineData(nameof(ValuesModel.Words))]
    [InlineData(nameof(ValuesModel.Numbers))]
    [InlineData(nameof(ValuesModel.Bytes))]
    [InlineData(nameof(ValuesModel.Day))]
    [InlineData(nameof(ValuesModel.Date))]
    [InlineData(nameof(ValuesModel.Time))]
    [InlineData(nameof(ValuesModel.Document))]
    [InlineData(nameof(ValuesModel.Nested))]
    [InlineData(nameof(ValuesModel.Id))]
    [InlineData(nameof(ValuesModel.Ratio))]
    public void Additional_values_read_as_the_api_sends_them(string name)
    {
        var options = Options(b => b.RegisterColumnsInfo<ValuesModel>("a"));
        var log = new ValuesModel
        {
            Words = ["a", "b"],
            Numbers = [1, 2],
            Bytes = [1, 2],
            Day = DayOfWeek.Friday,
            Date = new DateOnly(2026, 1, 2),
            Time = new TimeOnly(3, 4, 5),
            Document = JsonDocument.Parse("{\"a\":[1,null]}"),
            Nested = new Inner { FirstName = "é<b>", Missing = null },
            Id = new Guid("11111111-2222-3333-4444-555555555555"),
            Ratio = 1.5m
        };

        // the API serializes each log by its runtime type
        var api = JsonSerializer.SerializeToElement<object>(log, JsonSerializerOptionsFactory.GetDefaultOptions)
            .GetProperty(JsonNamingPolicy.CamelCase.ConvertName(name));
        var text = Row(log, options).Columns.Single(p => p.Name == name).Text;

        // arrays and objects are compared by value: the row does not escape what the API does
        if (api.ValueKind == JsonValueKind.String) text.Should().Be(api.GetString());
        else JsonNode.DeepEquals(JsonNode.Parse(text), JsonNode.Parse(api.GetRawText())).Should().BeTrue();
    }

    [Fact]
    public void Array_and_object_values_are_not_escaped()
    {
        var options = Options(b => b.RegisterColumnsInfo<ValuesModel>("a"));
        string[] words = ["\u00E9", "\U0001F600", "<b>", "a\"\\\n"];
        var log = new ValuesModel { Words = words, Nested = new Inner { FirstName = "\u00E9<b>" } };

        var properties = Row(log, options).Columns;

        var text = properties.Single(p => p.Name == nameof(ValuesModel.Words)).Text;
        text.Should().Contain("\u00E9").And.Contain("\U0001F600").And.Contain("<b>");
        JsonSerializer.Deserialize<string[]>(text).Should().Equal(words);
        properties.Single(p => p.Name == nameof(ValuesModel.Nested)).Text.Should().Be("{\"firstName\":\"\u00E9<b>\"}");
    }

    [Fact]
    public void Code_column_that_is_not_a_string_is_formatted_from_its_json()
    {
        var options = Options(b => b.RegisterColumnsInfo<ValuesModel>("a"));
        var log = new ValuesModel { Document = JsonDocument.Parse("{\"a\":1}") };

        var property = Row(log, options).Columns.Single(p => p.Name == nameof(ValuesModel.Document));

        property.Kind.Should().Be(LogPropertyKind.Code);
        property.Text.Should().Be("{\"a\":1}");
        property.Code!.Kind.Should().Be(CodeKind.Json);
    }

    [Fact]
    public void Value_that_cannot_be_serialized_is_shown_as_its_text()
    {
        var options = Options(b => b.RegisterColumnsInfo<ThrowingModel>("a"));
        var log = new ThrowingModel { Odd = new Unserializable(), Number = double.NaN };

        Row(log, options).Columns.Select(p => p.Text).Should().Equal("odd", "NaN");
    }

    [Fact]
    public void Column_that_cannot_be_read_leaves_the_other_columns_and_rows()
    {
        var options = Options(b => b.RegisterColumnsInfo<ComputedModel>("a"));

        Row(new ComputedModel { RawOrderId = "none" }, options).Columns.Select(p => (p.Name, p.Text))
            .Should().Equal(("RawOrderId", "none"), ("OrderId", "(could not be read)"));
        Row(new ComputedModel { RawOrderId = "7" }, options).Columns.Select(p => (p.Name, p.Text))
            .Should().Equal(("RawOrderId", "7"), ("OrderId", "7"));
    }

    [Fact]
    public void Code_column_that_cannot_be_read_is_shown_as_text()
    {
        var options = Options(b => b.RegisterColumnsInfo<ThrowingCodeModel>("a"));

        Row(new ThrowingCodeModel(), options).Columns.Should().ContainSingle()
            .Which.Should().Match<LogPropertyModel>(p => p.Kind == LogPropertyKind.Text && p.Text == "(could not be read)");
    }

    [Fact]
    public void Static_and_indexed_properties_are_omitted()
    {
        var options = Options(b => b.RegisterColumnsInfo<StaticModel>("a"));

        Row(new StaticModel(), options).Columns.Select(p => p.Name).Should().Equal("Own");
    }

    [Fact]
    public void Numbers_use_the_invariant_culture()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            var options = Options(b => b.RegisterColumnsInfo<TypedModel>("a"));

            Row(new TypedModel { Ratio = 1.5 }, options).Columns.Single(p => p.Name == "Ratio").Text.Should().Be("1.5");
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Null_level_message_and_property_do_not_throw()
    {
        var options = Options(b => b.RegisterColumnsInfo<TypedModel>("a"));

        var row = Row(new TypedModel { Level = null, Message = null }, options);

        row.Level.Should().BeEmpty();
        row.Message.Should().BeEmpty();
        row.Columns.Select(p => p.Name).Should().Equal("Flag", "Created", "Offset", "Ratio");
    }

    [Fact]
    public void Model_without_the_registered_columns_does_not_throw()
    {
        var options = Options(b => b.RegisterColumnsInfo<TypedModel>("a"));

        Row(new LogModel(), options).Columns.Should().BeEmpty();
    }

    private class RemovedModel : LogModel
    {
        [RemovedColumn] public override string Exception { get; set; }

        [RemovedColumn] public override string Properties { get; set; }
    }

    private class ValuesModel : LogModel
    {
        public string[] Words { get; set; }

        public List<int> Numbers { get; set; }

        public byte[] Bytes { get; set; }

        public DayOfWeek Day { get; set; }

        public DateOnly Date { get; set; }

        public TimeOnly Time { get; set; }

        [CodeColumn(CodeType.Json)] public JsonDocument Document { get; set; }

        public Inner Nested { get; set; }

        public Guid Id { get; set; }

        public decimal Ratio { get; set; }
    }

    private class Inner
    {
        public string FirstName { get; set; }

        public string Missing { get; set; }
    }

    private class ThrowingModel : LogModel
    {
        public Unserializable Odd { get; set; }

        public double Number { get; set; }
    }

    private class ComputedModel : LogModel
    {
        public string RawOrderId { get; set; } = string.Empty;

        public int OrderId => int.Parse(RawOrderId);
    }

    private class ThrowingCodeModel : LogModel
    {
        [CodeColumn(CodeType.Json)] public string Payload => throw new InvalidOperationException("no value");
    }

    private class Unserializable
    {
        public string Value => throw new InvalidOperationException("no value");

        public override string ToString() => "odd";
    }

    private class StaticModel : LogModel
    {
        public static string Shared => "shared";

        public string Own => "own";

        public string this[int index] => "item";
    }

    private class TypedModel : LogModel
    {
        [CodeColumn(CodeType.Json)] public string Payload { get; set; }

        public bool Flag { get; set; }

        public DateTime Created { get; set; }

        public DateTime? Updated { get; set; }

        public DateTimeOffset Offset { get; set; }

        public double Ratio { get; set; }

        public string Name { get; set; }

        // the JSON API leaves it out, so the React UI never shows it (PostgresLogModel.LogEvent)
        [JsonIgnore] public string Secret { get; set; }
    }
}
