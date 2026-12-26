# Razor UI spike: results

Date: 2026-12-25. Code: branch `spike/razor-ui` (from `a33fda2`, never merged; commits `6902535`, `976f326`, `663a61c`). SDKs 10.0.405 / 11.0.101.

## Gate verdict: PASS, with one required middleware change

Static Razor components render from `SerilogUiMiddleware` in packaged, Release-published, Production hosts on `net10.0` and `net11.0`, with no host changes. The final run had 216 checks, 0 failed (table below).

It did **not** pass with the plain `RazorComponentResult` approach. `RazorComponentResult` adds `blazor-enhanced-nav: allow` to its response. In a Blazor Web App host, following an in-app link to `/serilog-ui/` then DOM-patches our page into the Blazor document: the URL changes, our module script never runs, and the host's `_blazor/disconnect` goes to `/serilog-ui/_blazor/disconnect` (400 on net10, 404 on net11). This happened in every Blazor config on both frameworks. The page shell must remove the header (change 4 below).

## Method

- `Serilog.UI` and `Serilog.Ui.Domain` packed with `dotnet pack -c Release` into a local folder; hosts restored them with a separate `NUGET_PACKAGES`.
- Each host: `dotnet publish -c Release -f <tfm>`, started from the publish folder with `ASPNETCORE_ENVIRONMENT=Production` on a free loopback port. HTTP checks plus Playwright Chromium.
- Host **a**: `WebApplication.CreateBuilder` (also `CreateSlimBuilder`), no `AddControllers`, no `AddRazor*`. Host **b**: MVC, JWT bearer, `AddScopedPolicyAuthFilter` (policy: authenticated + claim `role=admin`). Host **c**: the `dotnet new blazor --interactivity Server` template of each framework.
- All hosts use an in-memory `IDataProvider`. No database, no Docker. The `WebApi` and sample apps were not run (Task 11).
- `subpath logs/`: `WithServerSubPath("logs/")` behind a local proxy that strips `/logs`.
- The React bundle is not built in the spike; the Razor page is served only when `options.UseRazorUi()` is set (spike stand-in for the opt-in of Task 4).

## Other checks

| Check | Result | Evidence |
|---|---|---|
| `Serilog.UI` nupkg has no `staticwebassets` / `_content` | PASS | Contents: nuspec, README, icon, LICENSE, `lib/net10.0/Serilog.Ui.Web.dll`, `lib/net11.0/Serilog.Ui.Web.dll`, NuGet metadata. No `staticwebassets`, `build`, `content` or `contentFiles`. Also true with a dummy `wwwroot/dist` and `node_modules` present. |
| Published a/b have no static web assets | PASS | Only `<app>.staticwebassets.endpoints.json` with `"Endpoints":[]`, which the Web SDK writes itself. No `wwwroot`, no `_content`. |
| Existing tests | PASS | `dotnet test tests/Serilog.Ui.Web.Tests`: 97/97 on net10.0 and net11.0 with the new SDK. |
| `ProjectReference` consumer (like the sample apps) | FAIL, then PASS | With only the SDK change, publishing an app that references the project copied `package.json`, `tsconfig*.json` and `wwwroot/spike/*` into its output. Fixed by change 2. Re-published: clean, page and JS still 200. Checked on net10.0 only. |

## Changes that worked

1. `Serilog.Ui.Web.csproj`: `Sdk="Microsoft.NET.Sdk.Razor"` and `<StaticWebAssetsEnabled>false</StaticWebAssetsEnabled>`. No new package references.
2. Same file:
   ```xml
   <Content Remove="wwwroot/**;*.json" />
   <EmbeddedResource Include="wwwroot/spike/*" LogicalName="Serilog.Ui.Web.RazorAssets.%(Filename)%(Extension)" />
   ```
3. `AddSerilogUi`: `services.AddRazorComponents();` (nothing else).
4. Page render:
   ```csharp
   context.Response.OnStarting(() =>
   {
       context.Response.Headers.Remove("blazor-enhanced-nav");
       return Task.CompletedTask;
   });
   await new RazorComponentResult<SpikePage>(parameters).ExecuteAsync(context);
   ```
5. Middleware, when opted in: a second `StaticFileMiddleware` with `RequestPath = /{RoutePrefix}/assets`, `EmbeddedFileProvider(assembly, "Serilog.Ui.Web.RazorAssets")`, whose `next` is the existing static file middleware's `Invoke`.
6. Fragment route matched before the catch-all; runs inside `IAuthorizationFilterService.CheckAccessAsync`, sets `Cache-Control: no-store`, renders with `RazorComponentResult<T>`.
7. Asset and fragment URLs are absolute: `Request.PathBase` + `/` + `ServerSubPath` (trimmed) + `/` + `RoutePrefix`.

## For later tasks

- **Test the header.** Add a unit test that the shell response has no `blazor-enhanced-nav` header. With the header removed, a Blazor link does one enhanced-nav fetch and then a full load; that is expected.
- **Redirect behind a path-stripping proxy (existing behaviour, unchanged).** `GET /logs/serilog-ui` returns `301 Location=http://host/serilog-ui/`: `RedirectHomeAsync` ignores `ServerSubPath`. The `redirect` rows for `subpath logs/` below only assert the 301, so this is not covered by their PASS. Consider fixing it in Task 4.
- `ServerSubPath` and `UsePathBase` are concatenated. An app that sets both for the same segment would get it twice.
- 403 fragment responses have an empty body and no content type; the JS must branch on the status.
- Policy auth needs `UseAuthentication` to run before `UseSerilogUi`. JWT `role` claims are renamed by default (`MapInboundClaims`); the spike host turned that off for its policy. That was a test-host mistake, not a library issue.
- No `Set-Cookie` and no antiforgery requirement on any GET checked; no `UseAntiforgery`, `UseRouting` or endpoint mapping needed by the library. The page response had no `Cache-Control`; set one if the shell should not be cached.
- `AddRazorComponents()` before or after the host's `AddRazorComponents().AddInteractiveServerComponents()` both work.
- `<script src type="module">` inside a `.razor` document component compiles without warnings. The build had 0 warnings.
- Razor output is encoded: `<img src=x onerror=…>` and `<b>` arrived as text.
- A .NET 10 Blazor template host uses a fixed `<base href="/">`; the test host was changed to honour the path base for the `pathbase` rows.
- Host c logs `SectionRegistry` warnings on the Counter page (static `HeadOutlet`, interactive `PageTitle`). This looks like template behaviour; I did not run the template without serilog-ui to confirm.
- Not checked: Development environment, trimming/AOT, IIS, forms or antiforgery (not used by the design), Basic auth.

## First run (before fixes)

200 checks, 24 failed:

| Failures | Cause | Fix |
|---|---|---|
| b: `fragment-200-token`, `browser-ui` (all configs, both frameworks; 16) | Test host: JWT inbound claim mapping renamed `role`, so the policy failed | `MapInboundClaims = false` in host b |
| c: `order-before`, `order-after`, `pathbase` (6) | **Real:** enhanced navigation, see verdict | Change 4 |
| c: `prefix my-test` (2) | Test host: nav link hard-coded `serilog-ui/` | Link follows the prefix |

## Final run: every check

`c` has no subpath counter checks: the Blazor template itself cannot run behind a path-stripping proxy, so only the serilog-ui checks ran there.

| Host | Config | Check | net10.0 | net11.0 | Evidence (net10.0; net11.0 same unless shown) |
|---|---|---|---|---|---|
| a | default | page | PASS | PASS | GET /serilog-ui/ -> 200 text/html; charset=utf-8; marker=true; encoded=true; no Set-Cookie, no Cache-Control; blazor-enhanced-nav=none |
| a | default | redirect | PASS | PASS | GET /serilog-ui -> 301 Location=http://127.0.0.1:{port}/serilog-ui/ |
| a | default | css | PASS | PASS | GET /serilog-ui/assets/spike.css?v=1 -> 200 text/css |
| a | default | js | PASS | PASS | GET /serilog-ui/assets/spike.js?v=1 -> 200 text/javascript |
| a | default | fragment | PASS | PASS | GET /serilog-ui/spike/ui/logs -> 200 text/html; charset=utf-8; cache-control=no-store; `<table id="spike-logs">…` encoded row |
| a | default | browser-ui | PASS | PASS | fetch 200; css colour rgb(1, 128, 3); rows 1; _content requests 0; console errors 0 |
| a | prefix my-test | page | PASS | PASS | GET /my-test/ -> 200 text/html; charset=utf-8; marker=true; encoded=true; no Set-Cookie, no Cache-Control; blazor-enhanced-nav=none |
| a | prefix my-test | redirect | PASS | PASS | GET /my-test -> 301 Location=http://127.0.0.1:{port}/my-test/ |
| a | prefix my-test | css | PASS | PASS | GET /my-test/assets/spike.css?v=1 -> 200 text/css |
| a | prefix my-test | js | PASS | PASS | GET /my-test/assets/spike.js?v=1 -> 200 text/javascript |
| a | prefix my-test | fragment | PASS | PASS | GET /my-test/spike/ui/logs -> 200 text/html; charset=utf-8; cache-control=no-store; `<table id="spike-logs">…` encoded row |
| a | prefix my-test | browser-ui | PASS | PASS | fetch 200; css colour rgb(1, 128, 3); rows 1; _content requests 0; console errors 0 |
| a | subpath logs/ | page | PASS | PASS | GET /logs/serilog-ui/ -> 200 text/html; charset=utf-8; marker=true; encoded=true; no Set-Cookie, no Cache-Control; blazor-enhanced-nav=none |
| a | subpath logs/ | redirect | PASS | PASS | GET /logs/serilog-ui -> 301 Location=http://127.0.0.1:{port}/serilog-ui/ |
| a | subpath logs/ | css | PASS | PASS | GET /logs/serilog-ui/assets/spike.css?v=1 -> 200 text/css |
| a | subpath logs/ | js | PASS | PASS | GET /logs/serilog-ui/assets/spike.js?v=1 -> 200 text/javascript |
| a | subpath logs/ | fragment | PASS | PASS | GET /logs/serilog-ui/spike/ui/logs -> 200 text/html; charset=utf-8; cache-control=no-store; `<table id="spike-logs">…` encoded row |
| a | subpath logs/ | browser-ui | PASS | PASS | fetch 200; css colour rgb(1, 128, 3); rows 1; _content requests 0; console errors 0 |
| a | pathbase /base | page | PASS | PASS | GET /base/serilog-ui/ -> 200 text/html; charset=utf-8; marker=true; encoded=true; no Set-Cookie, no Cache-Control; blazor-enhanced-nav=none |
| a | pathbase /base | redirect | PASS | PASS | GET /base/serilog-ui -> 301 Location=http://127.0.0.1:{port}/base/serilog-ui/ |
| a | pathbase /base | css | PASS | PASS | GET /base/serilog-ui/assets/spike.css?v=1 -> 200 text/css |
| a | pathbase /base | js | PASS | PASS | GET /base/serilog-ui/assets/spike.js?v=1 -> 200 text/javascript |
| a | pathbase /base | fragment | PASS | PASS | GET /base/serilog-ui/spike/ui/logs -> 200 text/html; charset=utf-8; cache-control=no-store; `<table id="spike-logs">…` encoded row |
| a | pathbase /base | browser-ui | PASS | PASS | fetch 200; css colour rgb(1, 128, 3); rows 1; _content requests 0; console errors 0 |
| a | slim builder | page | PASS | PASS | GET /serilog-ui/ -> 200 text/html; charset=utf-8; marker=true; encoded=true; no Set-Cookie, no Cache-Control; blazor-enhanced-nav=none |
| a | slim builder | redirect | PASS | PASS | GET /serilog-ui -> 301 Location=http://127.0.0.1:{port}/serilog-ui/ |
| a | slim builder | css | PASS | PASS | GET /serilog-ui/assets/spike.css?v=1 -> 200 text/css |
| a | slim builder | js | PASS | PASS | GET /serilog-ui/assets/spike.js?v=1 -> 200 text/javascript |
| a | slim builder | fragment | PASS | PASS | GET /serilog-ui/spike/ui/logs -> 200 text/html; charset=utf-8; cache-control=no-store; `<table id="spike-logs">…` encoded row |
| a | slim builder | browser-ui | PASS | PASS | fetch 200; css colour rgb(1, 128, 3); rows 1; _content requests 0; console errors 0 |
| b | default | page | PASS | PASS | GET /serilog-ui/ -> 200 text/html; charset=utf-8; marker=true; encoded=true; no Set-Cookie, no Cache-Control; blazor-enhanced-nav=none |
| b | default | redirect | PASS | PASS | GET /serilog-ui -> 301 Location=http://127.0.0.1:{port}/serilog-ui/ |
| b | default | css | PASS | PASS | GET /serilog-ui/assets/spike.css?v=1 -> 200 text/css |
| b | default | js | PASS | PASS | GET /serilog-ui/assets/spike.js?v=1 -> 200 text/javascript |
| b | default | fragment-403-no-token | PASS | PASS | GET /serilog-ui/spike/ui/logs -> 403 -; body length 0; invalid token -> 403; wrong role -> 403 |
| b | default | fragment-200-token | PASS | PASS | 200 text/html; charset=utf-8; cache-control=no-store; `<table id="spike-logs">…` encoded row |
| b | default | browser-ui | PASS | PASS | anonymous fetch 403; fetch 200; css colour rgb(1, 128, 3); rows 1; _content requests 0; console errors 0 |
| b | prefix my-test | page | PASS | PASS | GET /my-test/ -> 200 text/html; charset=utf-8; marker=true; encoded=true; no Set-Cookie, no Cache-Control; blazor-enhanced-nav=none |
| b | prefix my-test | redirect | PASS | PASS | GET /my-test -> 301 Location=http://127.0.0.1:{port}/my-test/ |
| b | prefix my-test | css | PASS | PASS | GET /my-test/assets/spike.css?v=1 -> 200 text/css |
| b | prefix my-test | js | PASS | PASS | GET /my-test/assets/spike.js?v=1 -> 200 text/javascript |
| b | prefix my-test | fragment-403-no-token | PASS | PASS | GET /my-test/spike/ui/logs -> 403 -; body length 0; invalid token -> 403; wrong role -> 403 |
| b | prefix my-test | fragment-200-token | PASS | PASS | 200 text/html; charset=utf-8; cache-control=no-store; `<table id="spike-logs">…` encoded row |
| b | prefix my-test | browser-ui | PASS | PASS | anonymous fetch 403; fetch 200; css colour rgb(1, 128, 3); rows 1; _content requests 0; console errors 0 |
| b | subpath logs/ | page | PASS | PASS | GET /logs/serilog-ui/ -> 200 text/html; charset=utf-8; marker=true; encoded=true; no Set-Cookie, no Cache-Control; blazor-enhanced-nav=none |
| b | subpath logs/ | redirect | PASS | PASS | GET /logs/serilog-ui -> 301 Location=http://127.0.0.1:{port}/serilog-ui/ |
| b | subpath logs/ | css | PASS | PASS | GET /logs/serilog-ui/assets/spike.css?v=1 -> 200 text/css |
| b | subpath logs/ | js | PASS | PASS | GET /logs/serilog-ui/assets/spike.js?v=1 -> 200 text/javascript |
| b | subpath logs/ | fragment-403-no-token | PASS | PASS | GET /logs/serilog-ui/spike/ui/logs -> 403 -; body length 0; invalid token -> 403; wrong role -> 403 |
| b | subpath logs/ | fragment-200-token | PASS | PASS | 200 text/html; charset=utf-8; cache-control=no-store; `<table id="spike-logs">…` encoded row |
| b | subpath logs/ | browser-ui | PASS | PASS | anonymous fetch 403; fetch 200; css colour rgb(1, 128, 3); rows 1; _content requests 0; console errors 0 |
| b | pathbase /base | page | PASS | PASS | GET /base/serilog-ui/ -> 200 text/html; charset=utf-8; marker=true; encoded=true; no Set-Cookie, no Cache-Control; blazor-enhanced-nav=none |
| b | pathbase /base | redirect | PASS | PASS | GET /base/serilog-ui -> 301 Location=http://127.0.0.1:{port}/base/serilog-ui/ |
| b | pathbase /base | css | PASS | PASS | GET /base/serilog-ui/assets/spike.css?v=1 -> 200 text/css |
| b | pathbase /base | js | PASS | PASS | GET /base/serilog-ui/assets/spike.js?v=1 -> 200 text/javascript |
| b | pathbase /base | fragment-403-no-token | PASS | PASS | GET /base/serilog-ui/spike/ui/logs -> 403 -; body length 0; invalid token -> 403; wrong role -> 403 |
| b | pathbase /base | fragment-200-token | PASS | PASS | 200 text/html; charset=utf-8; cache-control=no-store; `<table id="spike-logs">…` encoded row |
| b | pathbase /base | browser-ui | PASS | PASS | anonymous fetch 403; fetch 200; css colour rgb(1, 128, 3); rows 1; _content requests 0; console errors 0 |
| c | order-after | page | PASS | PASS | GET /serilog-ui/ -> 200 text/html; charset=utf-8; marker=true; encoded=true; no Set-Cookie, no Cache-Control; blazor-enhanced-nav=none |
| c | order-after | redirect | PASS | PASS | GET /serilog-ui -> 301 Location=http://127.0.0.1:{port}/serilog-ui/ |
| c | order-after | css | PASS | PASS | GET /serilog-ui/assets/spike.css?v=1 -> 200 text/css |
| c | order-after | js | PASS | PASS | GET /serilog-ui/assets/spike.js?v=1 -> 200 text/javascript |
| c | order-after | fragment | PASS | PASS | GET /serilog-ui/spike/ui/logs -> 200 text/html; charset=utf-8; cache-control=no-store; `<table id="spike-logs">…` encoded row |
| c | order-after | browser-ui | PASS | PASS | fetch 200; css colour rgb(1, 128, 3); rows 1; _content requests 0; console errors 0 |
| c | order-after | counter-before | PASS | PASS | clicked -> "Current count: 1"; websocket ws://127.0.0.1:{port}/_blazor?id=… |
| c | order-after | counter-after-full-load | PASS | PASS | visited /serilog-ui/, then clicked -> "Current count: 1" |
| c | order-after | nav-link-to-ui | PASS | PASS | Blazor nav link -> /serilog-ui/; fetch 200; rows 1; colour rgb(1, 128, 3) |
| c | order-after | counter-after-back | PASS | PASS | browser Back, then clicked -> "Current count: 1" |
| c | order-after | blazor-clean | PASS | PASS | _content requests 0; console errors 0 |
| c | order-before | page | PASS | PASS | GET /serilog-ui/ -> 200 text/html; charset=utf-8; marker=true; encoded=true; no Set-Cookie, no Cache-Control; blazor-enhanced-nav=none |
| c | order-before | redirect | PASS | PASS | GET /serilog-ui -> 301 Location=http://127.0.0.1:{port}/serilog-ui/ |
| c | order-before | css | PASS | PASS | GET /serilog-ui/assets/spike.css?v=1 -> 200 text/css |
| c | order-before | js | PASS | PASS | GET /serilog-ui/assets/spike.js?v=1 -> 200 text/javascript |
| c | order-before | fragment | PASS | PASS | GET /serilog-ui/spike/ui/logs -> 200 text/html; charset=utf-8; cache-control=no-store; `<table id="spike-logs">…` encoded row |
| c | order-before | browser-ui | PASS | PASS | fetch 200; css colour rgb(1, 128, 3); rows 1; _content requests 0; console errors 0 |
| c | order-before | counter-before | PASS | PASS | clicked -> "Current count: 1"; websocket ws://127.0.0.1:{port}/_blazor?id=… |
| c | order-before | counter-after-full-load | PASS | PASS | visited /serilog-ui/, then clicked -> "Current count: 1" |
| c | order-before | nav-link-to-ui | PASS | PASS | Blazor nav link -> /serilog-ui/; fetch 200; rows 1; colour rgb(1, 128, 3) |
| c | order-before | counter-after-back | PASS | PASS | browser Back, then clicked -> "Current count: 1" |
| c | order-before | blazor-clean | PASS | PASS | _content requests 0; console errors 0 |
| c | prefix my-test | page | PASS | PASS | GET /my-test/ -> 200 text/html; charset=utf-8; marker=true; encoded=true; no Set-Cookie, no Cache-Control; blazor-enhanced-nav=none |
| c | prefix my-test | redirect | PASS | PASS | GET /my-test -> 301 Location=http://127.0.0.1:{port}/my-test/ |
| c | prefix my-test | css | PASS | PASS | GET /my-test/assets/spike.css?v=1 -> 200 text/css |
| c | prefix my-test | js | PASS | PASS | GET /my-test/assets/spike.js?v=1 -> 200 text/javascript |
| c | prefix my-test | fragment | PASS | PASS | GET /my-test/spike/ui/logs -> 200 text/html; charset=utf-8; cache-control=no-store; `<table id="spike-logs">…` encoded row |
| c | prefix my-test | browser-ui | PASS | PASS | fetch 200; css colour rgb(1, 128, 3); rows 1; _content requests 0; console errors 0 |
| c | prefix my-test | counter-before | PASS | PASS | clicked -> "Current count: 1"; websocket ws://127.0.0.1:{port}/_blazor?id=… |
| c | prefix my-test | counter-after-full-load | PASS | PASS | visited /my-test/, then clicked -> "Current count: 1" |
| c | prefix my-test | nav-link-to-ui | PASS | PASS | Blazor nav link -> /my-test/; fetch 200; rows 1; colour rgb(1, 128, 3) |
| c | prefix my-test | counter-after-back | PASS | PASS | browser Back, then clicked -> "Current count: 1" |
| c | prefix my-test | blazor-clean | PASS | PASS | _content requests 0; console errors 0 |
| c | subpath logs/ | page | PASS | PASS | GET /logs/serilog-ui/ -> 200 text/html; charset=utf-8; marker=true; encoded=true; no Set-Cookie, no Cache-Control; blazor-enhanced-nav=none |
| c | subpath logs/ | redirect | PASS | PASS | GET /logs/serilog-ui -> 301 Location=http://127.0.0.1:{port}/serilog-ui/ |
| c | subpath logs/ | css | PASS | PASS | GET /logs/serilog-ui/assets/spike.css?v=1 -> 200 text/css |
| c | subpath logs/ | js | PASS | PASS | GET /logs/serilog-ui/assets/spike.js?v=1 -> 200 text/javascript |
| c | subpath logs/ | fragment | PASS | PASS | GET /logs/serilog-ui/spike/ui/logs -> 200 text/html; charset=utf-8; cache-control=no-store; `<table id="spike-logs">…` encoded row |
| c | subpath logs/ | browser-ui | PASS | PASS | fetch 200; css colour rgb(1, 128, 3); rows 1; _content requests 0; console errors 0 |
| c | pathbase /base | page | PASS | PASS | GET /base/serilog-ui/ -> 200 text/html; charset=utf-8; marker=true; encoded=true; no Set-Cookie, no Cache-Control; blazor-enhanced-nav=none |
| c | pathbase /base | redirect | PASS | PASS | GET /base/serilog-ui -> 301 Location=http://127.0.0.1:{port}/base/serilog-ui/ |
| c | pathbase /base | css | PASS | PASS | GET /base/serilog-ui/assets/spike.css?v=1 -> 200 text/css |
| c | pathbase /base | js | PASS | PASS | GET /base/serilog-ui/assets/spike.js?v=1 -> 200 text/javascript |
| c | pathbase /base | fragment | PASS | PASS | GET /base/serilog-ui/spike/ui/logs -> 200 text/html; charset=utf-8; cache-control=no-store; `<table id="spike-logs">…` encoded row |
| c | pathbase /base | browser-ui | PASS | PASS | fetch 200; css colour rgb(1, 128, 3); rows 1; _content requests 0; console errors 0 |
| c | pathbase /base | counter-before | PASS | PASS | clicked -> "Current count: 1"; websocket ws://127.0.0.1:{port}/base/_blazor?id=… |
| c | pathbase /base | counter-after-full-load | PASS | PASS | visited /base/serilog-ui/, then clicked -> "Current count: 1" |
| c | pathbase /base | nav-link-to-ui | PASS | PASS | Blazor nav link -> /base/serilog-ui/; fetch 200; rows 1; colour rgb(1, 128, 3) |
| c | pathbase /base | counter-after-back | PASS | PASS | browser Back, then clicked -> "Current count: 1" |
| c | pathbase /base | blazor-clean | PASS | PASS | _content requests 0; console errors 0 |
