# Razor UI, Plan 1: Spike and Log Viewer

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Prove static Razor rendering works inside the library, then ship an opt-in Razor log viewer that matches the React one.

**Architecture:** `SerilogUiMiddleware` stays the only entry point. It returns a page shell without log data; one plain JS module fetches HTML fragments from `/ui/filters` and `/ui/logs` with the `Authorization` header. Fragments are Razor components rendered with `HtmlRenderer`, behind the existing authorization filters.

**Tech Stack:** ASP.NET Core Razor components (static SSR), C#, plain JavaScript and CSS, xUnit, NSubstitute, FluentAssertions, Playwright for .NET.

**Spec:** `docs/superpowers/specs/2026-12-25-razor-ui-dashboard-alerts-design.md`

## Plan set

| Plan | Spec phases | Written when |
|---|---|---|
| **1. Spike and log viewer (this file)** | 0, 1 | Now |
| 2. Correlation ID filter | 2 | After this plan |
| 3. Log statistics | 3 | After this plan |
| 4. Dashboard, header chart and level counts | 4 | After plan 3 |
| 5. Alerts | 5 | After this plan |
| 6. Remove React, release 5.0 | 6 | After plans 1 to 5 |

## Global Constraints

- Branch from up-to-date `master`. The .NET 11 work is already merged (#231).
- `Serilog.Ui.Web` targets `net10.0;net11.0`; `Serilog.Ui.Core` targets `netstandard2.1`.
- Host apps need no new calls: no MVC, hub, antiforgery or static-asset middleware.
- No log data, provider names or counts without passing the authorization filters.
- Log content is never rendered as raw HTML. Only `HeadContent` and `BodyContent`, which the host developer supplies, may use `MarkupString`.
- Assets are embedded resources. Nothing may depend on `_content/`.
- No Node, npm or bundler for the new UI.
- React stays the default. Existing tests pass unchanged. `/api/keys` and `/api/logs` do not change.
- Razor component classes and their parameter types are public because the Razor compiler requires it. Everything else new is `internal` unless stated.
- Commands run from the repo root in PowerShell.
- Test projects and samples suppress `SERILOGUI001` where they call `UseRazorUi()`.

## Review Focus

1. **A details dialog is open when live refresh fires:** the dialog stays open and the table is not replaced. (Task 11)
2. **An older, slower search response arrives after a newer one:** the newer result stays on screen. (Task 8)
3. **A filter changes while on page 5:** the page resets to 1, so the user does not see an empty table. (Task 8)
4. **Malformed, very deeply nested, or DTD-bearing JSON/XML:** shown as plain text; nothing is expanded or fetched. (Task 5)
5. **Access is lost during live refresh:** refresh stops, old log rows are cleared and login is offered once, not every 5 seconds. (Task 9)

## File Structure

```
src/Serilog.Ui.Core/Models/FetchLogsQuery.cs            add Create(...)
src/Serilog.Ui.Web/
  SerilogUiMiddleware.cs                                route /ui/*, choose assets
  Models/UiOptions.cs                                   opt-in switch
  Authorization/Filters/BasicAuthenticationFilter.cs    Basic credentials
  Endpoints/SerilogUiAppRoutes.cs                       render the shell when opted in
  Endpoints/ISerilogUiFragments.cs                      fragment contract
  Endpoints/SerilogUiFragments.cs                       load data, render fragments
  Endpoints/SerilogUiFragmentsDecorator.cs              authorization
  RazorUi/UiPaths.cs                                    base path
  RazorUi/ComponentResponse.cs                          render a component to the response
  RazorUi/LogPageQuery.cs                               page URL <-> FetchLogsQuery
  RazorUi/CodeFormatter.cs                              JSON/XML to tokens
  RazorUi/LogTableModel.cs, LogTableModelBuilder.cs     view models
  RazorUi/Components/{Shell,Filters,LogTable,LogDetails,Paging,CodeBlock,ErrorPanel}.razor
  RazorUi/Assets/{serilog-ui.js,serilog-ui.css,favicon.ico}
tests/Serilog.Ui.Web.Tests/RazorUi/                     unit and HTTP tests
tests/Serilog.Ui.Web.Browser.Tests/                     Playwright tests
```

---

### Task 1: Spike (throwaway)

**Files:** everything on branch `spike/razor-ui`, never merged. Result: `docs/superpowers/specs/2026-12-25-razor-ui-spike-results.md` on the feature branch.

The spec names the two sample apps. `WebApi` needs Docker for SQL Server, so the spike uses small hosts with the same composition and an in-memory provider. The real samples are checked in Task 12.

- [ ] **Step 1:** Create `spike/razor-ui` from `master`. Change `Serilog.Ui.Web` to `Microsoft.NET.Sdk.Razor` with `<StaticWebAssetsEnabled>false</StaticWebAssetsEnabled>`, call `services.AddRazorComponents()` in `AddSerilogUi`, and render one component from the middleware with `RazorComponentResult`. Embed one JS and one CSS file.
- [ ] **Step 2:** Pack a consumable build:

```powershell
dotnet pack src/Serilog.Ui.Core -c Release -o artifacts/spike -p:Version=5.0.0-spike.1
dotnet pack src/Serilog.Ui.Web -c Release -o artifacts/spike -p:Version=5.0.0-spike.1
```

- [ ] **Step 3:** Outside the repo, create three hosts that reference the package from that folder: (a) minimal API without MVC, (b) MVC with JWT bearer and `AddScopedPolicyAuthFilter`, (c) a Blazor Web App using interactive server mode. Publish each with `dotnet publish -c Release` and run it from the publish folder with `ASPNETCORE_ENVIRONMENT=Production`, on both `net10.0` and `net11.0`.
- [ ] **Step 4:** Check and record each result:

| Check | Pass means |
|---|---|
| Component renders in (a) | 200, `text/html`, component markup present |
| Assets in all hosts | JS and CSS return 200 with correct content types; no `_content/` requests |
| Prefix `my-test`, `WithServerSubPath("logs/")`, and `UsePathBase("/base")` | Page, asset and fragment URLs resolve |
| JWT in (b) | Fragment returns 403 without a token and 200 with a valid one via `fetch` |
| Blazor app (c) | Its counter still works, on pages before and after visiting `/serilog-ui/` |

- [ ] **Step 5: Gate.** If rendering, packaged assets or the Blazor host fails, stop and report to the maintainer. Otherwise commit the results file:

```powershell
git switch -c feature/razor-ui master
git add docs/superpowers
git commit -m "docs: add razor ui design, plan and spike results"
```

---

### Task 2: `FetchLogsQuery.Create`

**Files:** Modify `src/Serilog.Ui.Core/Models/FetchLogsQuery.cs`. Test `tests/Serilog.Ui.Web.Tests/RazorUi/FetchLogsQueryCreateTest.cs`.

**Interfaces:**
- Produces:

```csharp
public static FetchLogsQuery Create(
    int page = 1, int count = 10, string? databaseKey = null, string? level = null, string? search = null,
    DateTime? startDate = null, DateTime? endDate = null,
    SearchOptions.SortProperty sortOn = SearchOptions.SortProperty.Timestamp,
    SearchOptions.SortDirection sortBy = SearchOptions.SortDirection.Desc);
```

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact]
public void Create_uses_one_based_page_and_keeps_values()
{
    var start = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    var query = FetchLogsQuery.Create(3, 25, "db", "Error", "text", start, null, SortProperty.Level, SortDirection.Asc);

    query.CurrentPage.Should().Be(3);
    query.Page.Should().Be(2); // providers use a zero-based page
    query.Count.Should().Be(25);
    query.DatabaseKey.Should().Be("db");
    query.Level.Should().Be("Error");
    query.SearchCriteria.Should().Be("text");
    query.StartDate.Should().Be(start);
    query.EndDate.Should().BeNull();
    query.SortOn.Should().Be(SortProperty.Level);
    query.SortBy.Should().Be(SortDirection.Asc);
}

[Theory]
[InlineData(0, 10)]
[InlineData(1, 0)]
public void Create_rejects_values_below_one(int page, int count)
    => FluentActions.Invoking(() => FetchLogsQuery.Create(page, count)).Should().Throw<ArgumentOutOfRangeException>();
```

- [ ] **Step 2:** Run `dotnet test tests/Serilog.Ui.Web.Tests --filter FetchLogsQueryCreateTest`. Expected: build error, `Create` not defined.
- [ ] **Step 3:** Implement `Create`. Leave `ParseQuery` behaviour as it is.
- [ ] **Step 4:** Run the same command. Expected: PASS on both frameworks.
- [ ] **Step 5:** `git commit -am "feat(core): add FetchLogsQuery.Create"` after `git add` of the new test.

---

### Task 3: Basic filter

Done. The behaviour is in the design, under authorization.

---

### Task 4: Opt-in switch, assets and page shell

**Files:** Modify `Serilog.Ui.Web.csproj`, `Models/UiOptions.cs`, `SerilogUiMiddleware.cs`, `Endpoints/SerilogUiAppRoutes.cs`, `Extensions/ServiceCollectionExtensions.cs`. Create `RazorUi/UiPaths.cs`, `RazorUi/Components/Shell.razor`, `RazorUi/Assets/*`. Test `tests/Serilog.Ui.Web.Tests/RazorUi/ShellTest.cs`, `UiPathsTest.cs`, `RazorUiFactory.cs`, `FakeDataProvider.cs`.

**Interfaces:**
- Produces:

```csharp
// UiOptions
[Experimental("SERILOGUI001")] public UiOptions UseRazorUi();
internal bool RazorUiEnabled { get; }

// no trailing slash, e.g. "/logs/serilog-ui"
internal static class UiPaths { public static string GetBasePath(HttpRequest request, UiOptions options); }

public sealed record ShellModel(string BasePath, AuthenticationType AuthType, bool BlockHomeAccess, bool ShowBrand,
    string HomeUrl, string HeadContent, string BodyContent, string AssetVersion);
```

- Shell contract used by the JS: `<body class="serilog-ui-app" data-base-path data-auth-type data-blocked>`; empty containers `#filters`, `#logs`, `#notifications`; `#access-denied`; `dialog#login` (only for Basic and Jwt).
- Test helpers: `RazorUiFactory(Action<ISerilogUiOptionsBuilder>? services = null, Action<UiOptions>? ui = null)`, which enables the Razor UI and registers `FakeDataProvider`. `FakeDataProvider` has settable `Logs`, `Total`, `Exception`, `Delay` and records `LastQuery` and `CallCount`; its name is `"fake"` unless given another.

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory] // server sub-path wins, as in the current UI; otherwise PathBase is used
[InlineData("", "", "/serilog-ui")]
[InlineData("/base", "", "/base/serilog-ui")]
[InlineData("", "logs/", "/logs/serilog-ui")]
[InlineData("/base", "/logs", "/logs/serilog-ui")]
public void GetBasePath_returns_expected(string pathBase, string subPath, string expected)
```

`ShellTest`, over HTTP:

```csharp
Shell_has_no_protected_data()          // provider named "secret-db" => body does not contain "secret-db"; FakeDataProvider.CallCount is 0
Shell_injects_head_and_body_content()  // InjectStylesheet("/a.css"), InjectJavascript("/b.js") => both tags present, unescaped
Shell_encodes_home_url()               // WithHomeUrl("/\"><script>x</script>") => no "<script>x" in body
Shell_hides_brand_when_asked()         // HideSerilogUiBrand() => no "Serilog UI" link
Blocked_shell_returns_200_and_flag()   // failing filter + EnableAuthorizationOnAppRoutes() => 200, data-blocked="true"
Assets_are_served_with_content_type()  // /assets/serilog-ui.js => 200 text/javascript; .css => 200 text/css
Shell_is_not_blazor_enhanced_nav()     // response has no "blazor-enhanced-nav" header (spike finding: Blazor hosts would patch the page in and never run our script)
Shell_is_not_cached()                  // Cache-Control: no-store
Redirect_keeps_the_server_sub_path()   // UseRazorUi + WithServerSubPath("logs/"): GET /serilog-ui?table=a => 301, Location path "/logs/serilog-ui/" and query "?table=a"
React_stays_default()                  // without UseRazorUi() IAppStreamLoader.GetIndex() is called and /ui/logs is not handled as a fragment
```

- [ ] **Step 2:** Run `dotnet test tests/Serilog.Ui.Web.Tests --filter "ShellTest|UiPathsTest"`. Expected: build errors for the missing types.
- [ ] **Step 3:** Project setup: Razor SDK and `StaticWebAssetsEnabled=false` as proven in Task 1. Embed `RazorUi/Assets/*` with `LogicalName="Serilog.Ui.Web.RazorAssets.%(Filename)%(Extension)"`. Keep the `wwwroot/dist` items. Add `<Content Remove="wwwroot/**;*.json" />`, otherwise the Razor SDK copies `package.json`, `tsconfig*.json` and `wwwroot` into the publish output of apps that use a project reference (spike finding). Copy `src/style/favicon.ico`.
- [ ] **Step 4:** Implement the interfaces above. Reuse the sub-path logic in `SerilogUiAppRoutes.ConstructRoutesPrefix`; its existing tests stay green. When opted in, the middleware serves the `RazorAssets` namespace at `/{RoutePrefix}/assets`, and `GetHomeAsync` renders `Shell`. Render through one shared helper, `RazorUi/ComponentResponse.cs` (`internal static Task WriteAsync<T>(HttpContext context, object parameters, int statusCode = 200) where T : IComponent`), which also sets `Cache-Control: no-store`; Task 7 uses the same helper. When opted in, `RedirectHomeAsync` redirects to `BasePath` + `/` + query; the React path keeps its current redirect. Asset URLs are absolute from `BasePath` and end in `?v={AssetVersion}` (assembly informational version, URL-encoded).
- [ ] **Step 5:** Run `dotnet test tests/Serilog.Ui.Web.Tests`. Expected: all PASS, old and new.
- [ ] **Step 6:** Commit: `feat(web): add opt-in razor ui shell`

---

### Task 5: JSON/XML formatter

**Files:** Create `RazorUi/CodeFormatter.cs`, `RazorUi/Components/CodeBlock.razor`. Test `CodeFormatterTest.cs`, `CodeBlockTest.cs`, and `ComponentRenderer.cs` (test helper around `HtmlRenderer`).

**Interfaces:**
- Produces:

```csharp
public enum CodeKind { Plain, Json, Xml }
public enum CodeTokenType { Text, Punctuation, Name, String, Number, Keyword }
public sealed record CodeToken(string Text, CodeTokenType Type);
public sealed record CodeContent(CodeKind Kind, IReadOnlyList<CodeToken> Tokens);

internal static class CodeFormatter { public static CodeContent Format(string content, CodeKind kind); }
// test helper
internal static class ComponentRenderer { public static Task<string> RenderAsync<T>(object parameters) where T : IComponent; }
```

- `CodeBlock` takes `[Parameter] CodeContent Content` and renders `<pre data-copy-source>` with one `<span class="tok-{type}">` per token.

- [ ] **Step 1: Write the failing tests.** `Text(c)` joins the token texts.

```csharp
Json_is_indented_by_four_spaces()     // {"a":1} => "{\n    \"a\": 1\n}" (normalise line endings)
Json_keeps_unicode_and_number_text()  // {"n":1.10,"s":"é<b>"} => contains "1.10" and "é<b>"
Json_tokens_are_typed()               // {"a":"x","b":1,"c":true,"d":null} => Name "a", String "x", Number 1, Keyword true and null
Xml_is_indented()                     // <a><b>1</b></a> => three lines
Invalid_content_is_plain()            // "{oops", "<a>", "" => Kind Plain, Text equals input
Deep_json_is_plain()                  // 10,000 nested arrays => Kind Plain, no exception
Xml_with_dtd_is_plain()               // "<!DOCTYPE a [<!ENTITY x \"boom\">]><a>&x;</a>" => Kind Plain, Text equals input
CodeBlock_encodes_content()           // "<img src=x onerror=alert(1)>" for every CodeKind => html contains "&lt;img", not "<img"
```

- [ ] **Step 2:** Run `dotnet test tests/Serilog.Ui.Web.Tests --filter "CodeFormatterTest|CodeBlockTest"`. Expected: build errors.
- [ ] **Step 3:** Implement. JSON: walk a `JsonDocument` with its default depth limit; use `GetRawText()` for numbers and relaxed escaping for strings, since Razor does the HTML encoding. XML: read with `DtdProcessing.Prohibit` and `XmlResolver = null`. Any parse failure returns the original text as one `Text` token.
- [ ] **Step 4:** Run again. Expected: PASS.
- [ ] **Step 5:** Commit: `feat(web): add json and xml formatting for razor ui`

---

### Task 6: Page query and view models

**Files:** Create `RazorUi/LogPageQuery.cs`, `LogTableModel.cs`, `LogTableModelBuilder.cs`. Test `LogPageQueryTest.cs`, `LogTableModelBuilderTest.cs`.

**Interfaces:**
- Consumes: `FetchLogsQuery.Create`, `CodeFormatter.Format`, `CodeContent`.
- Produces:

```csharp
public sealed record LogPageQuery(string Table, string? Level, string? Search, DateTime? StartDate, DateTime? EndDate,
    int Page, int EntriesPerPage, SearchOptions.SortProperty SortOn, SearchOptions.SortDirection SortBy)
{
    public static LogPageQuery Parse(IQueryCollection query, IReadOnlyList<string> tables, IEnumerable<string> disabledSortTables);
    public bool HasInvalidDateRange { get; }   // StartDate > EndDate
    public string ToQueryString();             // "?table=..." plus non-default values, in record order
    public FetchLogsQuery ToFetchLogsQuery();
}

public enum LogPropertyKind { Text, Boolean, DateTime, Code }
public sealed record LogPropertyModel(string Name, LogPropertyKind Kind, string Text, CodeContent? Code);
public sealed record LogRowModel(int RowNo, string Level, string Timestamp, string Message,
    CodeContent? Exception, IReadOnlyList<LogPropertyModel> Properties);
public sealed record LogTableModel(LogPageQuery Query, IReadOnlyList<LogRowModel> Rows, int Total, int TotalPages,
    bool ShowException, bool SortDisabled, bool ExpandDropdowns);

internal static class LogTableModelBuilder
{
    public static LogTableModel Build(IEnumerable<LogModel> logs, int total, LogPageQuery query, UiOptions options);
}
```

- [ ] **Step 1: Write the failing tests**

`LogPageQueryTest` rules, one test each, with `tables = ["a", "b"]`:

| Input | Expected |
|---|---|
| empty query | `a`, page 1, 10 entries, Timestamp, Desc, no filters |
| `table=missing` | `a` |
| `page=0`, `page=x` | 1 |
| `entriesPerPage=` 25 / 7 | 25 / 10; allowed values are 10, 25, 50, 100 |
| `level=` Error / Nope / null | `Error` / null / null; allowed values are the six Serilog levels |
| `startDate=null`, `startDate=junk` | null (old bookmarks can contain the text `null`) |
| `startDate=2026-01-02T03:04:05.000Z` | that instant, `Kind` UTC |
| `search=a%2Bb%25` | `a+b%` |
| `sortOn=Level`, table listed in `disabledSortTables` | Timestamp |
| start after end | `HasInvalidDateRange` is true |
| all values set | `Parse(ToQueryString())` equals the original |

`LogTableModelBuilderTest`:

```csharp
Total_pages_rounds_up_and_is_at_least_one()     // 101/10 => 11; 0/10 => 1
Timestamp_uses_round_trip_format()              // Utc => ends with "Z"; Unspecified => no suffix, as the JSON API does today
Exception_is_plain_for_registered_tables()      // RegisterExceptionAsStringForProviderKey => CodeKind.Plain
Exception_uses_property_type_otherwise()        // PropertyType "json" and "Json" => CodeKind.Json
Empty_exception_is_null()
Removed_columns_are_omitted()                   // custom LogModel with [RemovedColumn] on Exception and Properties
Additional_columns_are_typed_and_ordered()      // bool, DateTime, DateTime?, string, [CodeColumn(Json)] => kinds as expected, Code entries last, Properties last of all
Null_level_message_and_property_do_not_throw()  // rendered as empty; null additional values are omitted
```

- [ ] **Step 2:** Run `dotnet test tests/Serilog.Ui.Web.Tests --filter "LogPageQueryTest|LogTableModelBuilderTest"`. Expected: build errors.
- [ ] **Step 3:** Implement. Dates without an offset are read as server-local, like `FetchLogsQuery.ParseQuery`, then converted to UTC. Additional columns come from `UiOptions.ColumnsInfo[table]`; read values by reflection from the runtime type and choose the kind from the value's type, with `CodeType` Json/Xml taking priority. `Properties` is Json when `PropertyType` is "json" (ignoring case), otherwise Xml. Numbers use the invariant culture.
- [ ] **Step 4:** Run again. Expected: PASS.
- [ ] **Step 5:** Commit: `feat(web): add log page query and view models`

---

### Task 7: Filter and log fragments

**Files:** Create `Endpoints/ISerilogUiFragments.cs`, `SerilogUiFragments.cs`, `SerilogUiFragmentsDecorator.cs`, and components `Filters`, `LogTable`, `LogDetails`, `Paging`, `ErrorPanel`. Modify `SerilogUiMiddleware.cs`, `ServiceCollectionExtensions.cs`. Test `FragmentsTest.cs`.

**Interfaces:**
- Consumes: all of Tasks 4 to 6 (render through `ComponentResponse.WriteAsync`), `AggregateDataProvider`, `IAuthorizationFilterService.CheckAccessAsync`.
- Produces:

```csharp
internal interface ISerilogUiFragments : ISerilogUiOptionsSetter { Task GetFiltersAsync(); Task GetLogsAsync(); }
```

- HTML contract for the JS:
  - Filters: `<form id="filter-form">` with fields named `table`, `level`, `startDate`, `endDate` (`datetime-local`, `step="1"`), `search`, and a reset button `data-action="reset"`.
  - Logs: root `<section data-canonical-query="...">`; controls named `entriesPerPage`, `sortOn`, `page` (go-to-page) and button `data-action="toggle-sort" data-value="Asc|Desc"`; page links `<a data-page="N" href="...">`; each row has buttons `data-dialog="id"` and matching `<dialog id>`; times are `<time datetime="..." data-format="date|time|full">`; copy buttons `data-action="copy"`.
  - Cells have `data-label` so CSS can show rows as cards on small screens.

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory] [InlineData("ui/filters")] [InlineData("ui/logs")]
Fragments_return_403_and_empty_body_when_a_filter_denies(string path)  // sync, async and Basic without header; CallCount is 0
Filters_list_every_provider_key()
Logs_render_rows_and_canonical_query()       // ?table=nope&page=x => data-canonical-query="?table=fake"
Logs_pass_the_query_to_the_provider()        // ?page=2&entriesPerPage=25&level=Error => LastQuery.Page 1, Count 25, Level "Error"
Logs_encode_message_level_and_properties()   // "<script>alert(1)</script>" in each => never appears unencoded
Logs_with_start_after_end_return_400()       // text "Start date cannot be greater than end date"; CallCount is 0
Logs_empty_result_says_no_logs_found()
Logs_provider_failure_returns_500()          // local request in Development: contains the message; otherwise: does not; error is logged
Logs_client_abort_is_not_logged_as_error()
Expanded_dropdowns_render_open()             // WithExpandedDropdownsByDefault() => <details open>
Sort_is_disabled_for_registered_tables()     // sortOn select has disabled
Fragments_are_not_cached()                   // Cache-Control: no-store, on 200, 400, 403 and 500
Unknown_fragment_returns_404()               // /ui/other
Only_get_reaches_fragments()                 // POST /ui/logs is not handled by them
```

- [ ] **Step 2:** Run `dotnet test tests/Serilog.Ui.Web.Tests --filter FragmentsTest`. Expected: FAIL.
- [ ] **Step 3:** Implement. Match `/ui/*` before the catch-all, only when `RazorUiEnabled`. Resolve `ISerilogUiFragments` from `HttpContext.RequestServices`, so the public `Invoke` signature stays the same. Load all data before rendering starts, so failures can still set the status code. Pass `HttpContext.RequestAborted` to the provider.
- [ ] **Step 4:** Run `dotnet test tests/Serilog.Ui.Web.Tests`. Expected: all PASS.
- [ ] **Step 5:** Commit: `feat(web): add razor ui filter and log fragments`

---

### Task 8: Search, paging and history in the browser

**Files:** Create `tests/Serilog.Ui.Web.Browser.Tests/` (`net10.0` only; add to `Serilog.Ui.slnx`), `BrowserHost.cs`, `SearchTest.cs`. Modify `RazorUi/Assets/serilog-ui.js`, `serilog-ui.css`, `build/Build.Backend.Tests.cs`.

**Interfaces:**
- Consumes: shell and fragment HTML contracts; `FakeDataProvider` (link the file, do not copy it).
- Produces: `BrowserHost`, an xUnit fixture that runs a real Kestrel server on a free loopback port and exposes `BaseUrl`, `Provider`, and `NewPageAsync()`; JS function `loadLogs({ push })`, the only place that replaces `#logs`.

- [ ] **Step 1:** Create the project with `dotnet add package Microsoft.Playwright`, build it, and install the browser:

```powershell
pwsh tests/Serilog.Ui.Web.Browser.Tests/bin/Debug/net10.0/playwright.ps1 install chromium
```

- [ ] **Step 2: Write the failing tests**

```csharp
Opening_a_bookmark_fills_the_form_and_loads_matching_logs()  // ?table=fake&level=Error&page=2
Typing_waits_700_ms_and_enter_submits_at_once()              // one request after the pause; Enter => request within 300 ms
Changing_a_filter_resets_page_to_1()                         // from page=5, choose level Warning => URL has no page, table has rows
Paging_page_size_and_sort_update_the_url()
Back_and_forward_restore_url_form_and_rows()
Reset_keeps_only_the_first_table()
Older_response_does_not_replace_newer_one()                  // first request delayed 1 s, second fast => second result still shown after 1.5 s
Search_text_with_plus_percent_and_ampersand_round_trips()    // "a+b%&c" reaches LastQuery.SearchCriteria unchanged
Dates_are_sent_as_utc()                                      // browser zone Asia/Kolkata, 10:00 => LastQuery.StartDate is 04:30 UTC
Server_error_shows_the_error_panel_and_recovers()
```

- [ ] **Step 3:** Run `dotnet test tests/Serilog.Ui.Web.Browser.Tests`. Expected: FAIL.
- [ ] **Step 4:** Implement in `serilog-ui.js`. The page URL is the only state: user changes call `pushState`, the server's `data-canonical-query` is applied with `replaceState`, and `popstate` reloads. Every filter change except `page` and sort removes `page`. Date fields are always browser-local, as in the current UI. Each load aborts the previous one with `AbortController` and also ignores a response that is not the latest.
- [ ] **Step 5:** In `build/Build.Backend.Tests.cs`, add target `Backend_Browser_Install`, which runs the Playwright script with `install --with-deps chromium`. Make `Backend_Test` and `Backend_Test_Ci` depend on it, after `Backend_Compile`.
- [ ] **Step 6:** Run the browser tests. Expected: PASS. Commit: `feat(web): add razor ui search, paging and history`

---

### Task 9: Login and access denied

**Files:** Modify `serilog-ui.js`, `serilog-ui.css`, `Shell.razor`. Test `tests/Serilog.Ui.Web.Browser.Tests/LoginTest.cs`.

**Interfaces:**
- Consumes: `data-auth-type`, `data-blocked`, `dialog#login`, `loadLogs`.
- Produces: JS functions `authorizedFetch(url, options)`, used for every fragment, and `onForbidden()`.

- [ ] **Step 1: Write the failing tests**

```csharp
Jwt_login_sends_bearer_and_survives_reload()     // sessionStorage key serilog_ui_jwt_bearerToken
Basic_login_keeps_password_out_of_storage()      // serilog_ui_basic_user stored; password in neither storage; reload asks again
Jwt_sends_no_request_before_credentials_exist()
Basic_tries_once_and_asks_after_a_403()          // no credentials: one attempt without header; 200 => no login shown (local development); 403 => login, no further requests
Expired_or_invalid_jwt_shows_a_warning()         // "Token expired" and "Token invalid"
Blocked_home_opens_the_app_after_login()         // keeps the original query string
Blocked_home_without_login_type_shows_message()  // Custom => "You're not authorized to access the logs homepage!", no login button
Cookie_or_windows_auth_loads_without_login()     // Custom => requests sent straight away
Losing_access_during_live_refresh_stops_it()     // 403 on a tick => rows cleared, one login prompt, no further requests
Basic_login_shows_the_production_warning()
```

The live-refresh test needs the control from Task 11. Write it here, skipped with reason `"needs Task 11"`, and enable it there.

- [ ] **Step 2:** Run `dotnet test tests/Serilog.Ui.Web.Browser.Tests --filter LoginTest`. Expected: FAIL.
- [ ] **Step 3:** Implement. Basic credentials are encoded as UTF-8 before base64. JWT `exp` is checked on save, on load and once a minute, warning once per token. "Change" clears the credentials, the storage keys and the displayed logs.
- [ ] **Step 4:** Run again. Expected: PASS except the skipped test. Commit: `feat(web): add razor ui login`

---

### Task 10: New look and list

**Files:** Modify `Components/Shell.razor`, `Filters.razor`, `LogTable.razor`, `Paging.razor`, `LogPageQuery.cs`, `LogTableModel*.cs`, `Assets/*`. Create `TextHighlighter.cs`. Tests: `LogPageQueryTest.cs`, `TextHighlighterTest.cs`, `FragmentsTest.cs`, `Browser.Tests/LookTest.cs`.

**Look:** `docs/superpowers/specs/2026-12-26-razor-ui-mockup.html` and spec section 3a. Copy its colours and sizes. Not in this task: chart, level counts, Dashboard and Alerts links, correlation ID box, details panel (Task 11).

**Interfaces:**
- `LogPageQuery` gains `TimeRange? Range` (`15m`, `1h`, `24h`, `7d`; anything else is null). `Parse` drops `range` when a valid start or end date is present. `ToFetchLogsQuery(DateTime utcNow)` turns it into a start date with no end date.
- `internal static IReadOnlyList<(string Text, bool Match)> TextHighlighter.Split(string text, string? search)`: literal, case-insensitive; joined parts equal the input.
- Filters contract: radio groups `name="level"` and `name="range"` (`""`, `15m`, `1h`, `24h`, `7d`, `custom`); date fields visible only for `custom`; one select `name="sort"` with values like `Timestamp:Desc`; button `data-action="filters"` on small screens with the number of active filters.
- List contract: a real table; level badge is a button `data-level="Error"`; row has `data-row="N"` and a named button that opens details.

- [ ] **Step 1: Write the failing tests**

```csharp
Range_parses_known_values_and_ignores_others()
Range_is_dropped_when_dates_are_given()
Range_becomes_a_start_date_from_the_given_time()
Split_highlights_every_match_and_keeps_the_text()   // "Order orders" / "order"; regex characters; null and "" => one part
Logs_mark_search_matches_without_raw_html()         // search "<b>" => encoded inside <mark>
Logs_show_the_first_exception_line()
Choosing_a_range_updates_the_url_and_list()         // range=1h, page removed, startDate and endDate removed
Custom_range_shows_the_date_fields()
Old_bookmark_with_dates_selects_custom()
Clicking_a_level_badge_filters_by_it()
Slash_focuses_search_except_while_typing()
Phone_hides_filters_behind_a_button_with_count()    // 390x844; no sideways scroll at 320 px
Long_message_is_cut_to_three_lines()
Rows_from_another_day_show_the_date()
Theme_follows_system_and_remembers_the_choice()     // localStorage key serilog_ui_theme
Text_contrast_is_at_least_4_5()                     // computed styles, light and dark, every badge and muted text
```

- [ ] **Step 2:** Run them. Expected: FAIL.
- [ ] **Step 3:** Implement. Existing search, paging and login tests stay green; change only the ones whose markup contract changed, and list them in the report.
- [ ] **Step 4:** Compare screenshots with the mockup at 1280x800 light and dark, and 390x844.
- [ ] **Step 5:** Run all tests. Expected: PASS. Commit: `feat(web): add the new razor ui look`

---

### Task 11: Details panel, live refresh and time zone

**Files:** Modify `LogDetails.razor`, `LogTableModel*.cs`, `Shell.razor`, `Assets/*`. Test `LogTableModelBuilderTest.cs`, `FragmentsTest.cs`, `Browser.Tests/ViewerTest.cs`; enable the skipped test in `LoginTest.cs`.

**Interfaces:**
- One `<dialog id="details">` in the shell: opened with `show()` beside the list, with `showModal()` on small screens. Each row's content is in the log fragment as `<template data-details="N">`, because entries have no ID.
- Properties are rows of name and value when they are a JSON object or the Serilog `<properties>` XML; nested values are formatted code; anything else is one code block. Additional columns come first. Each row is `<div data-property="Name">`, so the correlation ID action can be added to it later.
- `WithExpandedDropdownsByDefault` opens nested values.

- [ ] **Step 1: Write the failing tests**

```csharp
Properties_become_rows()                         // JSON object, Serilog XML, nested value, invalid content => one code block
Details_open_from_row_and_close_with_escape()    // focus returns to the row
Previous_and_next_move_through_the_page()        // buttons and arrow keys; disabled at the ends
Copy_buttons_copy_the_full_text()                // exception, one value, all properties as JSON
Details_fill_the_screen_on_a_phone()             // 390x844, focus stays inside
Hostile_log_content_does_not_run()               // <img onerror> in message, exception, property name and value
Live_refresh_uses_the_selected_interval()        // off, 5s 15s 30s 1m 2m 5m 15m; off by default; use Playwright's clock
Live_refresh_waits_while_details_are_open()      // says it is paused; resumes after closing
Live_refresh_does_not_add_history_entries()
Local_utc_switch_changes_times_without_a_request() // 10:00:00 and 04:30:00 UTC, browser zone Asia/Kolkata
Keyboard_reaches_every_control_with_a_name()
```

- [ ] **Step 2:** Run them. Expected: FAIL.
- [ ] **Step 3:** Implement, then compare screenshots with the mockup as in Task 10.
- [ ] **Step 4:** Run all browser tests. Expected: PASS, none skipped. Commit: `feat(web): add razor ui details panel and live refresh`

---

### Task 12: Samples, docs and prerelease packaging

**Files:** Modify `samples/WebApp/Program.cs`, `samples/WebApi/Program.cs`, `README.md`, `Serilog.Ui.Core.csproj`, `Serilog.Ui.Web.csproj`, `build/Build.CI.GithubActions.cs`, generated `.github/workflows/*.yml`.

- [ ] **Step 1:** In both samples, enable the Razor UI when configuration `SerilogUi:UseRazorUi` is `true` (default `false`), suppressing `SERILOGUI001` at that line.
- [ ] **Step 2:** Run both samples with it on. `WebApi` needs Docker; if Docker is unavailable, report that check as not done. In each: search, open details, page, switch theme. In `WebApp`, also log in with a token from `/api/user` and repeat with `SerilogUi:AddServerSubPath=true`.
- [ ] **Step 3:** Compare against the spec's parity list side by side with React. List any difference in the PR description.
- [ ] **Step 4:** README: how to opt in, that it is experimental, and that CSS/JS written for the React markup will not apply.
- [ ] **Step 5:** Set `Serilog.Ui.Core` and `Serilog.Ui.Web` to `5.0.0-preview.1`. Add `Core` (`Serilog.Ui.Core`) as a release parameter, in `ReleaseInfos()` and in `OnWorkflowDispatchRequiredInputs`, so Core can be published with Web. Regenerate the workflows using the command in each file's header; do not edit them by hand. RavenDB and SQLite entries belong to the plans that change them, when those packages change.
- [ ] **Step 6:** Verify the package:

```powershell
dotnet pack src/Serilog.Ui.Core -c Release -o artifacts/preview
dotnet pack src/Serilog.Ui.Web -c Release -o artifacts/preview
```

Repeat Task 1 Step 4 with these packages in host (a). Expected: every check passes.
- [ ] **Step 7:** Run `dotnet test tests/Serilog.Ui.Web.Tests` and `dotnet test tests/Serilog.Ui.Web.Browser.Tests`. Expected: PASS. Commit: `docs: document the experimental razor ui`

Publishing the prerelease and merging are the maintainer's actions.
