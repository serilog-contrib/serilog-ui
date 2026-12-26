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
| `samples` | Two apps to try your changes in |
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

## Samples

`WebApp` starts its own MongoDB and needs no setup:

```powershell
dotnet run --project samples/WebApp -f net10.0 --launch-profile WebApp -- --SerilogUi:UseRazorUi=true
```

Open `/serilog-ui/`, choose Authorize, and paste the token from `/api/user`. Leave the last part of the command out for
the React UI.

`WebApi` starts SQL Server in Docker, and shows extra columns. Its page is at `/my-test/`.

## Add a package

1. Add the project and its test project to `Serilog.Ui.slnx`.
2. Reference `Serilog.Ui.Web`, and `Serilog.Ui.Core` with `PrivateAssets="all"`, as the other providers do.
3. Add the package to `.github/packages.json` and to the choices at the top of `.github/workflows/ci.yml`.
4. Allow it in the trusted publishing policy, as [Releasing](releasing.md#set-up-once) describes.
