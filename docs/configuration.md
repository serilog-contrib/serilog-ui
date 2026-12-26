# Configuration

There are two places to configure Serilog UI:

- `AddSerilogUi` on the services: where the logs are ([Providers](providers.md)) and who may read them
  ([Security](security.md))
- `UseSerilogUi` on the app: how the page is served and how it looks, described here

```csharp
app.UseSerilogUi(options => options
    .WithRoutePrefix("logs")
    .WithHomeUrl("https://example.com")
    .HideSerilogUiBrand());
```

## Options

| Method | What it does | Default |
|---|---|---|
| `WithRoutePrefix(prefix)` | The address of the page. It must not end with a slash. | `serilog-ui` |
| `WithServerSubPath(path)` | The path in front of the prefix, when a proxy removes it. See [Hosting](hosting.md). | none |
| `WithHomeUrl(url)` | Where the home button goes | `/` |
| `WithAuthenticationType(type)` | How a user logs in on the page: `Custom`, `Basic` or `Jwt`. See [Security](security.md). | `Custom` |
| `EnableAuthorizationOnAppRoutes()` | Runs the filters for the page too, not only for the logs. See [Security](security.md). | off |
| `HideSerilogUiBrand()` | Hides the link to Serilog UI | shown |
| `WithExpandedDropdownsByDefault()` | Opens the details that are folded by default | folded |
| `InjectStylesheet(path, media)` | Adds a stylesheet to the page. Call it once for each file. | none |
| `InjectJavascript(path, injectInHead, type)` | Adds a script to the page, at the end of the body or in the head | none |
| `UseRazorUi()` | Shows the new UI. Experimental. See [The Razor UI](razor-ui.md). | off |

## Order of the middleware

Call `UseSerilogUi` after `UseAuthentication` and `UseAuthorization`. Otherwise the filters do not know who the user is.

```csharp
app.UseAuthentication();
app.UseAuthorization();

app.UseSerilogUi();
```

## Your own CSS and JavaScript

Serve the files from your app, and pass their address:

```csharp
app.UseStaticFiles();

app.UseSerilogUi(options => options
    .InjectStylesheet("/css/logs.css")
    .InjectJavascript("/js/logs.js"));
```

The address is written into the page as it is. Never build it from something a user typed.

The markup of the React UI and the Razor UI is different, so a stylesheet for the one does not fit the other.

## Links to a view

The page keeps its filters in the address. Copy the address to share what you see. Whoever opens it still needs access
to the logs.
