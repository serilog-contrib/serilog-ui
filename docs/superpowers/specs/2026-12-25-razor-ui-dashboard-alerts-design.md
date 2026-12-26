# Razor UI, dashboard and alerts: design

Status: approved by the maintainer on 2026-12-25
Issues: [#153 Visualizing log data](https://github.com/serilog-contrib/serilog-ui/issues/153), [#81 Alerts](https://github.com/serilog-contrib/serilog-ui/issues/81)
Target release: 5.0.0

Items marked **(call)** were decided by the author of this document, not by the maintainer, and are open to correction.

## Intent

Replace the React app in `Serilog.Ui.Web` with a UI written in Razor components, add the log dashboard asked for in #153, and add the alerts asked for in #81.

The maintainer asked for the Blazor/Razor rewrite and chose static Razor components. **(call)** The assumed benefit is one .NET toolchain: no Node, Yarn, Vite or npm dependency updates.

## Goals

- `AddSerilogUi(...)` and `UseSerilogUi(...)` keep working without new calls in the host app.
- The new log viewer does everything the React one does (see Parity list).
- A dashboard shows total logs, logs by level, today's logs, today's errors, and a Hangfire-style histogram over time.
- Rules such as "20 errors in 5 minutes" send a notification to a webhook, Slack or email.
- All bundled providers support the dashboard and alerts.

## Non-goals

- Interactive Blazor (Server or WebAssembly) and SignalR.
- Creating or editing alert rules in the UI, or storing rules or alert history in a database.
- Coordinating alerts between app instances.
- Custom dashboards, and changes to how sinks write logs.

## Anti-goals

- Requiring the host app to add MVC, a hub, antiforgery or static-asset middleware.
- Serving any log data, counts or alert status without passing the authorization filters.
- Rendering log content as raw HTML.
- Breaking third-party `IDataProvider` implementations.

## Constraints

- `Serilog.Ui.Web` targets `net10.0;net11.0` on `master` (merged in #231). `Serilog.Ui.Core` and most providers target `netstandard2.1`.
- Basic and JWT credentials are held by the browser and sent in an `Authorization` header by JS. A normal page navigation does not carry them.
- `LogModel` has no unique ID, so there is no way to fetch one log entry later.
- Timestamps are not uniform: the SQL Server provider converts query dates to the web app host's local time zone (not the database server's); the PostgreSQL, MySQL/MariaDB, SQLite, MongoDB and RavenDB providers convert to UTC.

## Approaches

| Approach | Trade-off | Outcome |
|---|---|---|
| Static Razor components plus a small JS file | No host changes, existing auth model works. Needs some hand-written JS. | **Chosen by the maintainer** |
| Interactive Blazor Server | Almost no JS. Needs a hub, can clash with a host's own Blazor setup, usually needs sticky sessions, and tokens must be passed into the circuit. | Rejected |
| Blazor WebAssembly | Fully client-side C#. Large download for an embedded tool. | Rejected |

## Design

### 1. Rendering

`SerilogUiMiddleware` stays the single entry point. Components are rendered with `HtmlRenderer`, and `AddSerilogUi` registers no Razor component services. The spike used `RazorComponentResult`, which needs `AddRazorComponents()`: that adds antiforgery, Data Protection and a hosted service to every host, also to those that never opt in.

| Route under the prefix | Returns | Authorization |
|---|---|---|
| `/` and `/dashboard` | Page shell with no log data, provider names, counts or alert status | As today: filters run only with `EnableAuthorizationOnAppRoutes`, and a failure returns 200 with the access-denied view |
| `/ui/filters` | Provider list and search form | Always filtered |
| `/ui/logs` | Table, paging and detail dialogs | Always filtered |
| `/ui/dashboard/total`, `/ui/dashboard/summary`, `/ui/dashboard/recent`, `/ui/dashboard/history` | Dashboard sections | Always filtered |
| `/ui/alerts` | Alert status | Always filtered |
| `/api/keys`, `/api/logs` | JSON, same shape | Unchanged |
| `/assets/*` | Embedded CSS, JS, icon | None, as today |

- All routes are GET. `/ui/*` must be matched before the current catch-all that returns the home page.
- A rejected fragment request returns 403 and the JS opens the login dialog or the access-denied view.
- A failing fragment returns 500 with an error fragment. Exception details appear only for local requests in the Development environment. A proxy on the same machine that sends no `X-Forwarded-For` makes every request look local, so local alone is not enough. The JSON endpoints keep showing them for local requests.
- Fragment responses send `Cache-Control: no-store`. **(call)**
- `BasicAuthenticationFilter` accepts valid Basic credentials, or a local request in the Development environment. Everything else is "not authorized", never an exception.
- Assets stay embedded in the assembly and are served by the existing static file middleware. They must not depend on `_content/` static web assets, which would require host configuration.

### 2. Browser code

One plain JS module and one stylesheet, committed as source, with no build step. The JS is responsible for:

- keeping page URL, form and fragments in sync, including back/forward;
- adding the `Authorization` header to fragment requests;
- cancelling an outdated request when a newer one starts;
- live refresh, dialogs, copy buttons, theme, and formatting `<time>` elements as local or UTC.

Fragment routes accept the same parameter names as the page URL, and the server maps them to `FetchLogsQuery`. **(call)**

Credential storage is unchanged: the JWT and Basic user name go in `sessionStorage` under the current keys; the Basic password stays in memory only.

### 3. Parity list

- Filters: table, level, start/end date with seconds, search (700 ms debounce, Enter submits at once), reset.
- Page URL parameters: `table`, `level`, `search`, `startDate`, `endDate`, `page`, `entriesPerPage`, `sortOn`, `sortBy`. Existing bookmarks keep working.
- Page sizes 10/25/50/100, go-to-page, sort by Timestamp/Level/Message, sort disabled for providers in `DisabledSortOnKeys`.
- Additional and removed columns from `ColumnsInfo`; exception shown as plain text for `RenderExceptionAsStringKeys`.
- Detail dialogs for exception and enrichment data, with formatted and highlighted JSON/XML and copy buttons. Because entries have no ID, dialog content is included in the table fragment.
- Live refresh: 5s, 15s, 30s, 1m, 2m, 5m, 15m.
- Local/UTC switch, light/dark theme, mobile layout.
- Basic and JWT login, expired-JWT warning, access-denied page.
- Every `UiOptions` member, including `InjectStylesheet`, `InjectJavascript`, `WithServerSubPath` and `WithExpandedDropdownsByDefault`.

JSON/XML formatting and highlighting are done in C#. Content that cannot be parsed is shown as plain text. All log content goes through normal Razor encoding.

Formatting is limited, because every token is an element of the page: one document has at most 50,000 tokens, and all logs of a page share 200,000 tokens and 5,000,000 formatted characters. A row of a property list counts as 10 tokens. What does not fit is shown as plain text, so no content is lost. Search matches are marked in the first 2,000 characters of a text, 100 at most.

### 3a. Look and layout (decided 2026-12-26)

The maintainer chose the look in `2026-12-26-razor-ui-mockup.html` (picture next to it) after two earlier versions. It replaces the current layout and level colours. System fonts only.

- Blue header band with the three-bar logo, a raised search bar, the list and the details panel as cards.
- Time ranges: any time (default), 15 min, 1 hour, 24 hours, 7 days, custom. A relative range stays relative in the URL (`range=15m|1h|24h|7d`), so a bookmark or live refresh moves with the clock. `startDate`/`endDate` still work and win when both are given.
- Levels are one-click filters, one at a time, because providers accept one level. Clicking a level badge in the list does the same.
- One details panel per log replaces the two dialogs: message, exception, properties, copy, previous and next. Full screen on phones.
- On phones the filters are behind a button that shows how many are active.
- Error and Fatal rows have a coloured edge and tint; Warning has an edge.
- The first line of an exception shows under the message. For an exception stored as JSON, as MongoDB does, that is its class and message. Messages are cut at three lines; the panel shows everything. Search text is highlighted where it occurs literally. `/` focuses the search box.
- The row number column is dropped; sort is one menu.
- The activity chart and the per-level counts in the header come with phase 4. Until then the header shows the total and the level filters without counts. Dashboard and Alerts links appear with their pages.

### 3b. Correlation ID filter (decided 2026-12-26)

Exact match on one named property. The name is `CorrelationId` by default (what Serilog.Enrichers.ClientInfo writes) and can be configured. The details panel offers "Show all logs" for it, oldest first; a removable tag shows the active filter; the value is in the URL.

- `FetchLogsQuery` gains the property filter. A capability interface tells the UI which providers support it; for others the action is hidden, so unfiltered logs are never shown as filtered.
- Each provider reads its own storage: SQL Server XML or JSON, PostgreSQL json/jsonb, MySQL and SQLite JSON text, MongoDB and RavenDB nested fields, Elasticsearch `fields.*`. A dedicated column can be configured, so an index can be used.
- Property names and values are always parameters, never concatenated into a query.

### 4. Log statistics

A new optional interface in `Serilog.Ui.Core`:

```csharp
public interface ILogStatisticsProvider
{
    Task<long> CountAllAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LogCountBucket>> CountByLevelAsync(
        LogStatisticsQuery query, CancellationToken cancellationToken = default);
}

// Start is inclusive and End exclusive, both UTC. Interval is FiveMinutes, Hour or Day.
public sealed record LogStatisticsQuery(
    DateTime StartUtc, DateTime EndUtc, StatisticsInterval Interval, TimeSpan UtcOffset);

public sealed record LogCountBucket(DateTime StartUtc, string Level, long Count);
```

- Data providers implement it alongside `IDataProvider`, which is unchanged. For a provider that does not implement it, the dashboard says statistics are not available.
- `AggregateDataProvider` gains a lookup that returns the statistics provider for a key without changing the selected provider.
- `UtcOffset` is the viewer's offset. Buckets start on the viewer's five-minute, hour or day boundary. One offset applies to the whole range, so days around a daylight-saving change can be off by an hour. **(call)**
- Providers return only non-empty buckets; the UI fills the gaps.
- Levels are normalised to the six Serilog levels. Anything else is "Other", so totals still add up.
- Each provider reads timestamps the same way as its existing `FetchDataAsync`. SQL Server therefore converts using the web app host's time zone, so the dashboard and log list agree.
- Schema, table and column names come from each provider's existing internal options, covering both PostgreSQL sink types. Custom log models (`UseNpgSql<T>` and similar) must work. Letting users rename columns (#186) is not part of this work. **(call)**

Provider notes:

- **PostgreSQL:** start from the query and tests in PR #180, replacing its use of `DateTime.Today`. Both sink types must work.
- **Elasticsearch:** the level field has no guaranteed keyword index, so use one match filter per level inside a date histogram, not a terms aggregation.
- **RavenDB:** try a dynamic query first. If grouping by time is not possible that way, count per bucket and level with a bounded number of parallel queries. Do not deploy an index into the user's database.
- **Indexes:** the README recommends an index on timestamp and level. The library never creates that index.

### 5. Dashboard

```
[Logs] [Dashboard]                       Table: [logs v]
Show: [Warnings and errors] [All levels]      Local/UTC  Refresh
Total 1.2M  | Today 8,412 | Errors today 37 | Alerts 1

Recent                                        [1h] [24h]
  ▂▃▂▅█▃▂▁▁▂▇▃     bars, stacked by level
History                                       [7d] [30d]
  ▃▂▂▅▃▂█          bars, stacked by level
By level           Information ██████  Warning ██  Error █
```

- The log list stays the landing page. **(call)**
- Two histograms, following the Hangfire suggestion in [this #153 comment](https://github.com/serilog-contrib/serilog-ui/issues/153#issuecomment-2410656141): "last x hours" and "last x days".
  - **Recent:** 1h in 5-minute buckets or 24h in hourly buckets. Default 24h. Live refresh updates this chart, the cards and alert status.
  - **History:** 7d or 30d in daily buckets. Default 7d. It reloads on page load, filter change and manual refresh, not on live refresh. **(call)**
- Both charts show Warning, Error and Fatal by default, because Information would otherwise hide them. "All levels" shows everything, including "Other". **(call)**
- History uses bars, not Hangfire's filled area, so quiet days read as zero and each level stays clickable. **(call)**
- Both ranges, the level choice and the table are kept in the URL.
- "Today" follows the Local/UTC switch. "Errors today" counts Error and Fatal. **(call)**
- "By level" always shows all levels and covers the History range, not all time. **(call)**
- The all-time total has its own fragment, so a slow count does not delay the rest. It is cached for 60 seconds per provider key. **(call)**
- Charts are SVG produced by Razor components, with a text alternative and no reliance on colour alone.
- Clicking a chart segment opens the log list filtered to that table, level and time range. "Other" segments are not links.

### 6. Alerts

```csharp
builder.Services.AddSerilogUi(options => options
    .UseNpgSql(...)
    .AddAlerts(alerts => alerts
        .AddRule("Error spike", rule => rule
            .ForLevels("Error", "Fatal")
            .WhenCountReaches(20, within: TimeSpan.FromMinutes(5))
            .WithCooldown(TimeSpan.FromMinutes(30)))
        .NotifySlack(slackWebhookUrl)));
```

- Without `AddAlerts`, no background service runs and the UI shows no alert section.
- A rule has a unique name, one or more levels, a threshold, a window, a cooldown (default 30 minutes), optional search text and an optional provider key. Without a key it is checked separately against every provider. Invalid rules fail at startup.
- A `BackgroundService` checks rules every 30 seconds by default, creating a new DI scope per check because data providers are scoped and `AggregateDataProvider` holds a selection.
- Counting uses the total from `FetchDataAsync`, one call per level with a page size of 1. This works for third-party providers too. `FetchLogsQuery` needs a public factory method, because today it can only be built from a query string.
- One failing rule or provider does not stop the others, and checks never overlap.

State per rule and provider key:

| Situation | Result |
|---|---|
| Count reaches the threshold while OK | Becomes firing, sends an alert |
| Still at or above the threshold after the cooldown | Sends a reminder |
| Falls below the threshold | Becomes OK, sends "resolved" |
| Fires again within the cooldown of the last alert | Becomes firing, sends nothing until the cooldown ends |
| Resolves when no alert was sent for that firing | Sends nothing |
| Check fails | State is kept, status shows the check as failing |

- An alert counts as sent when at least one notifier succeeds. If all fail, the cooldown does not start and the next check tries again. A notifier that failed while another succeeded is not retried until the next reminder. The same rule applies to "resolved": if all notifiers fail, it is retried at the next check unless the rule fires again. **(call)**
- With MongoDB, a rule that uses search text makes the provider create its text index, exactly as a search in the viewer does today. Document this.

The Elasticsearch provider needs these fixes before alerts can rely on its counts. They also change what the viewer and `/api/logs` return:

- Failed responses are currently reported as zero results, which would falsely resolve an alert. Throw instead, except when the index does not exist, which still means zero logs. **(call)**
- When search text is used, a match in the exception currently bypasses the level and date filters. Apply those filters to both message and exception matches. **(call)**
- Request exact totals, because Elasticsearch 7 and later caps the reported total at 10,000 by default. **(call)**
- Notifications go through `IAlertNotifier` in Core. Generic webhook (JSON) and Slack incoming webhook ship in `Serilog.Ui.Web`. Email ships as `Serilog.Ui.Alerts.Email`, using MailKit. **(call)**
- Each notifier is called independently with a timeout and up to three attempts. A final failure is logged as Warning, so a rule on Error cannot trigger itself.
- Notifications contain rule name, provider key, count, threshold, window and time, plus a link if a public base URL is configured. They do not contain log messages, which may be sensitive. **(call)**
- Webhook URLs and SMTP credentials are never shown in the UI or written to logs.
- Limits to document: state is in memory, so a restart can repeat an alert; with several instances, enable alerts on one only.

## Delivery

| Phase | Content | Depends on |
|---|---|---|
| 0. Spike | Throwaway proof, see below | none |
| 1. Log viewer | Rendering, auth, assets, parity list | 0 |
| 2. Correlation ID | Core query field and capability, every provider, panel action and tag | 1 |
| 3. Statistics | Core contract and PostgreSQL first, then one PR per remaining provider | none |
| 4. Dashboard | Dashboard page, header chart and level counts | 1, and the contract from 3 |
| 5. Alerts | Engine and notifiers, then the status section, then the email package | 1 for the status section only |
| 6. Release | Remove React and its tooling, docs, 5.0.0 | 1 to 5 |

The spike must show that:

1. a component renders from the middleware in both sample apps, including `WebApi`, which has no MVC;
2. assets load when the library is used as a packed NuGet package in a published app;
3. route prefix, server sub-path and JWT login work;
4. a host with its own Blazor Web App is unaffected.

If 1, 2 or 4 fails, stop and return to the approach decision.

During phases 1 to 5 the React app stays the default. A public option marked `[Experimental]` turns on the new UI, and phase 6 removes that option. **(call)**

Phase 6 deletes the React source, `package.json` and Yarn files, the steps for the React UI in `ci.yml` and `sonar.yml`.

Phases 1 to 5 merge to `master` as they finish and are published only as 5.0 prereleases, with the new UI opt-in until phase 6. The maintainer chose this over holding everything until 5.0.

Packages are versioned separately, and `Serilog.UI` contains the Core assembly. Each provider takes the next version its own changes call for. A change of the Core contract needs a new version of `Serilog.UI` too. The new email package needs an entry in `.github/packages.json`. See `docs/releasing.md`. **(call)**

Existing PRs: #178 is superseded. #180 can be closed once its PostgreSQL work is carried over. Closing them is the maintainer's action.

### Breaking changes in 5.0

- Custom CSS or JS that targets the React/Mantine markup.
- Elasticsearch: failures appear as errors, search respects level and date for exception matches, and totals above 10,000 are exact.
- `IDataProvider` and the shape of the JSON endpoints do not change.

## Testing

- **Components:** rendering, encoding of hostile log content, column rules, SVG output, empty and error states.
- **Web:** every `/ui/*` route rejects unauthorized requests; the shell contains no protected data; route prefix and sub-path; missing and malformed Basic headers.
- **Providers:** one shared statistics test suite run against each real database container, covering range edges, non-UTC offsets including +05:30, unknown levels, custom log models, both PostgreSQL sink types and empty tables.
- **Elasticsearch:** failed response, missing index, search combined with level and dates, more than 10,000 matches.
- **Alerts:** every row of the state table with a fake clock; failing notifier; failing provider; overlapping checks.
- **Dashboard:** default level choice, both ranges, URL state, and live refresh leaving History alone.
- **Browser:** search, paging, back/forward, details, theme, both logins, live refresh and chart links, against the sample app.

Existing API tests must pass unchanged.

## Left to the builder

Component and file structure, JS organisation, exact styling and chart dimensions, SQL shape per provider, test libraries, names not fixed above, and how each phase is split into commits.
