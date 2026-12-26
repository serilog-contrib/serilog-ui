# Security

Logs often contain personal data, addresses of internal systems and details of errors. Decide who may read them before
you deploy.

> **Without a filter, everyone who can reach your app can read the logs.**

## Filters

A filter allows or refuses a request. Add filters inside `AddSerilogUi`:

```csharp
builder.Services.AddSerilogUi(options => options
    .AddScopedPolicyAuthFilter("LogReaders")
    .UseSqlServer(db => db.WithConnectionString(connectionString).WithTable("Logs")));
```

| Method | Allows |
|---|---|
| `AddScopedPolicyAuthFilter(policy)` | Users who meet an ASP.NET Core authorization policy of your app |
| `AddScopedBasicAuthFilter()` | One user name and password, from the configuration |
| `AddScopedBasicAuthFilter<T>()` | User names and passwords that your own class checks |
| `AddScopedAuthorizeLocalRequestsAuthFilter()` | Requests from the same computer. For development only. |
| `AddScopedSyncAuthFilter<T>()`, `AddScopedAsyncAuthFilter<T>()` | Whatever [your own filter](extending.md#a-filter-of-your-own) allows |

With more than one filter, **every** filter has to allow the request. A refused request for logs gets a 403.

### What the filters protect

The filters always protect the logs and the list of sources. By default the page itself, without any logs, opens for
everyone, so that a user can log in on it. To protect the page too, for example in an app that logs in with cookies:

```csharp
app.UseSerilogUi(options => options.EnableAuthorizationOnAppRoutes());
```

A refused user then sees a page that says so, in place of the log viewer.

## Choose a way to log in

### Your app uses cookies

The browser sends the cookie by itself. Use a policy, and protect the page too.

```csharp
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("LogReaders", policy => policy.RequireRole("Admin"));

builder.Services.AddSerilogUi(options => options
    .AddScopedPolicyAuthFilter("LogReaders")
    .UseSqlServer(db => db.WithConnectionString(connectionString).WithTable("Logs")));
```

```csharp
app.UseAuthentication();
app.UseAuthorization();

app.UseSerilogUi(options => options.EnableAuthorizationOnAppRoutes());
```

### Your app uses JWT bearer tokens

Use a policy, and let the page ask for the token:

```csharp
app.UseSerilogUi(options => options.WithAuthenticationType(AuthenticationType.Jwt));
```

The user pastes a token on the page, and the page sends it with every request for logs. Your app checks the token.
`AuthenticationType` is in the namespace `Serilog.Ui.Web.Models`.

### A user name and password

```csharp
builder.Services.AddSerilogUi(options => options
    .AddScopedBasicAuthFilter()
    .UseSqlServer(db => db.WithConnectionString(connectionString).WithTable("Logs")));
```

```csharp
app.UseSerilogUi(options => options.WithAuthenticationType(AuthenticationType.Basic));
```

The filter reads `SerilogUi:UserName` and `SerilogUi:Password` from the configuration. Keep the password out of the
repository: use user secrets during development, and environment variables or a secret store on a server. For more than
one user, or for hashed passwords, implement `IBasicAuthenticationService` and pass it to
`AddScopedBasicAuthFilter<T>()`.

A request without a user name and password is refused. The one exception is a request from the same computer while the
app runs in the `Development` environment.

This filter only accepts a user name and password. An app that combines it with another way to log in, such as a bearer
token, needs [a filter of its own](extending.md#a-filter-of-your-own).

Basic authentication sends the password with every request, so use HTTPS.

## Behind a proxy

A request counts as local when it comes from the same computer and has no `X-Forwarded-For` header. A proxy on the same
computer that does not set this header makes every visitor look local. So do not use
`AddScopedAuthorizeLocalRequestsAuthFilter` on a server.

## Before you go live

- [ ] At least one filter is registered, and it is not the filter for local requests.
- [ ] `/serilog-ui/api/logs` answers with 403 in a private browser window.
- [ ] The app only answers over HTTPS.
- [ ] `ASPNETCORE_ENVIRONMENT` is not `Development` on the server.
- [ ] The database user of the connection string can only read the log table. For MongoDB, see
      [Providers](providers.md#mongodb).
- [ ] Passwords, tokens and connection strings are not written to the logs in the first place.

## Report a vulnerability

Please do not open a public issue. [SECURITY.md](../SECURITY.md) says how to report it.
