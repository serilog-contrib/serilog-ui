# Development

## What you need

- The .NET 10 and the .NET 11 SDK
- Node.js 24, for the React UI
- Docker, for the tests of SQL Server, MySQL, MariaDB, PostgreSQL and RavenDB

## Layout

| Folder | What is in it |
|---|---|
| `src/Serilog.Ui.Core` | The types that the UI and the providers share. Not a package: it ships inside `Serilog.UI`. |
| `src/Serilog.Ui.Web` | The package `Serilog.UI`: the middleware, the filters, the Razor UI and the React UI |
| `src/Serilog.Ui.Web/RazorUi` | The Razor UI, with its stylesheet and script |
| `src/Serilog.Ui.Web/src` | The React UI |
| `src/Serilog.Ui.*Provider` | One package for each provider |
| `tests` | A test project for each package, and `Serilog.Ui.Common.Tests` with the tests that all providers share |
| `samples` | An app to try your changes in |
| `.github/packages.json` | The list of packages that CI tests and publishes |

## Build and test

```powershell
dotnet build Serilog.Ui.slnx
```

```powershell
dotnet test tests/Serilog.Ui.Web.Tests
```

The browser tests need a browser. Install it once, after a build:

```powershell
pwsh tests/Serilog.Ui.Web.Browser.Tests/bin/Debug/net10.0/playwright.ps1 install chromium
```

```powershell
dotnet test tests/Serilog.Ui.Web.Browser.Tests
```

The tests of most providers start the database in a container. MongoDB and Elasticsearch are downloaded and started
without Docker. On Windows on ARM, add `-a x64` for MongoDB.

## The React UI

Run these in `src/Serilog.Ui.Web`:

```powershell
corepack enable
```

```powershell
yarn install
```

| Command | What it does |
|---|---|
| `yarn start` | Starts the UI with made-up logs, without a backend |
| `yarn test` | Runs the tests |
| `yarn build` | Builds the files that go into the package `Serilog.UI` |

Without `yarn build`, an app that uses your local build answers with an error in place of the React page. The Razor UI
needs no build step.

## Sample

`samples/WebApp` is a small app with all providers. It uses PostgreSQL, and starts it in Docker:

```powershell
dotnet run --project samples/WebApp
```

Open <http://localhost:5103/serilog-ui/>. To write more logs, open `/write-logs`.

To try another provider, set its `Enabled` to `true` in `appsettings.json`, or do it for one run:

```powershell
dotnet run --project samples/WebApp -- --Providers:PostgreSql:Enabled=false --Providers:Sqlite:Enabled=true
```

SQLite needs no Docker. To use a database of your own, fill in its `ConnectionString`. With several providers, the page
has a menu to switch between them.

`Program.cs` also shows other ways to configure Serilog UI, as comments: filters, the address, how users log in, and your
own CSS and JavaScript.

## Add a package

1. Add the project and its test project to `Serilog.Ui.slnx`.
2. Reference `Serilog.Ui.Web`, and `Serilog.Ui.Core` with `PrivateAssets="all"`, as the other providers do.
3. Add the package to `.github/packages.json` and to the choices at the top of `.github/workflows/ci.yml`.
4. Allow it in the trusted publishing policy, as [Releasing](releasing.md#set-up-once) describes.
