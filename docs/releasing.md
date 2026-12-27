# Releasing

Every package has its own version, and is released on its own. **The version in the project file is the release switch:**
raise it, merge, and the package is published.

## Release one package

1. In the pull request with your change, raise `<Version>` in the project file of the package, such as
   `src/Serilog.Ui.MySqlProvider/Serilog.Ui.MySqlProvider.csproj`.
2. Add a line to [CHANGELOG.md](../CHANGELOG.md).
3. Merge the pull request to `master`.
4. When the tests have passed, approve the job `publish` in GitHub Actions.

The workflow then publishes the package and creates a tag and a GitHub release:

| Package | Tag |
|---|---|
| `Serilog.UI` | `v5.0.1` |
| `Serilog.UI.ElasticSearchProvider` | `v5.0.1-elastic` |
| `Serilog.UI.MongoDbProvider` | `v5.1.1-mongodb` |
| `Serilog.UI.MsSqlServerProvider` | `v5.0.1-mssql` |
| `Serilog.UI.MySqlProvider` | `v5.0.1-mysql` |
| `Serilog.UI.PostgreSqlProvider` | `v5.1.1-postgresql` |
| `Serilog.UI.RavenDbProvider` | `v5.0.1-ravendb` |
| `Serilog.UI.SqliteProvider` | `v5.0.1-sqlite` |

To release several packages, raise several versions in one pull request.

## What the workflow does

`.github/workflows/ci.yml` runs for every pull request, and for every push to `master` or a `release/` branch.

| You change | It tests | It publishes, after a merge |
|---|---|---|
| A provider, version not raised | That provider | Nothing |
| A provider, version raised | That provider | That provider |
| `Serilog.Ui.Web`, version not raised | `Serilog.UI` | Nothing |
| `Serilog.Ui.Web`, version raised | All packages, because they all depend on it | `Serilog.UI` |
| `Serilog.Ui.Core`, or a file that all packages share | All packages | Every package with a raised version |
| Only docs | Nothing | Nothing |

"Raised" means that the version is not on NuGet yet. The summary of the run lists what it found, and
also every other package that still waits for its release. A failed test stops the
release of all packages in that run.

## Rules

- **A provider depends on the version of `Serilog.UI` in the same commit.** That version has to be on NuGet, or in the
  same release. Otherwise the workflow stops.
- **Raise the version of `Serilog.UI` when you change `Serilog.Ui.Core`**, because `Serilog.UI` contains it. The core
  takes its own version from there.
- **A stable package cannot depend on a preview.** While `master` has a preview of `Serilog.UI`, a provider can only be
  released as a preview too. For a stable fix, start a `release/` branch from the last stable tag.
- **A published version is final.** NuGet does not accept the same version twice. Raise the version to fix a mistake.

Use [semantic versioning](https://semver.org): the last number for a fix, the middle one for a new feature, the first
one for a change that breaks an app. A preview ends in `-preview.1`, `-preview.2` and so on.

## Release by hand

In GitHub Actions, choose the workflow `CI`, then **Run workflow**, a branch and a package. It tests the package, and
publishes it if its version is not on NuGet yet. Only `master` and the `release/` branches publish. On any other branch it
only tests. Use this when an earlier release was not approved.

## When a release fails halfway

Open the run and choose **Re-run failed jobs**. It continues with the package that failed, and skips what is done. Do not
choose **Re-run all jobs**: that run looks at NuGet again, finds the versions there, and creates no missing tags.

NuGet needs some minutes to show a new package. If the run says that it found no commit for a package that was just
uploaded, wait, and run the failed jobs again.

The workflow only tags a package that was built from the commit of the run. If NuGet has the version from another
commit, for example because two merges waited for approval at the same time, the run stops. Then:

- re-run the failed jobs of the run that uploaded the package, or
- create the GitHub release by hand, with the tag from the table above and the commit that the error names.

The next release of a provider needs the tag of `Serilog.UI`.

## Set up once

The workflow uses [trusted publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing): GitHub proves to
nuget.org which workflow is running, and gets a key that is valid for one hour. No API key is stored on GitHub.

1. On GitHub, under **Settings > Environments**, create the environment `nuget`. Add the maintainers as required
   reviewers, and allow only the branches `master` and `release/*`.
2. On GitHub, under **Settings > Secrets and variables > Actions > Variables**, add `NUGET_USER` with the nuget.org
   user name of the person who makes the policy. Use the profile name, not the email address.
3. On nuget.org, under **Trusted Publishing**, that person adds a policy:

   | Field | Value |
   |---|---|
   | Repository owner | `serilog-contrib` |
   | Repository | `serilog-ui` |
   | Workflow file | `ci.yml` |
   | Environment | `nuget` |

   If the form asks which packages the policy covers, use `Serilog.UI*`.

The policy covers the packages of its owner. So that person has to be an owner of every package in
`.github/packages.json`.

## Analysis

`.github/workflows/sonar.yml` tests everything once a week, and sends the coverage to SonarCloud.
