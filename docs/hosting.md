# Hosting

## A different address

The page is at `/serilog-ui/`. To move it:

```csharp
app.UseSerilogUi(options => options.WithRoutePrefix("admin/logs"));
```

Now it is at `/admin/logs/`.

## Behind a proxy that removes a path

Suppose users open `https://example.com/shop/serilog-ui/`, and the proxy passes this to your app as `/serilog-ui/`. The
app cannot see `/shop`, but the browser needs it to find the files and the logs. Tell Serilog UI about it:

```csharp
app.UseSerilogUi(options => options.WithServerSubPath("shop"));
```

The React UI also needs this when the app itself has a base path: with `UsePathBase("/shop")`, or as an application
under a site in IIS. The Razor UI finds that base path by itself.

You do not need this when the app runs at the root of its domain.

Let the proxy set `X-Forwarded-For`. [Security](security.md#behind-a-proxy) says why.

## Many logs

Each page of logs runs a query on your log table, and a second query that counts the matches. On a large table:

- Add an index on the timestamp column, and one on the level column if you filter by level often.
- Delete old logs on a schedule.
- Prefer a time range over a search in all logs. In SQL databases, a text search has to read every row that
  the other filters leave over.

## Frameworks

Version 5 runs on .NET 10 and .NET 11. Version 4 runs on .NET 8, but it gets no more fixes.
