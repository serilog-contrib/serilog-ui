# Security Policy

## Supported Versions

| Version | Supported |
|---|---|
| The latest 5.x, previews too | Yes |
| 4.x and older | No |

Each package has its own version. A fix is released in the package it belongs to.

## Reporting a Vulnerability

1. **Do not** open a public issue, discussion or pull request.
2. Use [GitHub's private vulnerability reporting](https://github.com/serilog-contrib/serilog-ui/security/advisories/new).
3. Describe the problem, the package and version, how the UI is set up (the filters, the options, a proxy), the steps to
   reproduce it, and what an attacker can do with it.

When a fix is released, the advisory is published with credit to you, unless you ask not to be named.

## Security Model

- **The app decides who may read the logs.** Serilog UI has no users of its own. The filters that you register allow or
  refuse a request. Without a filter, everyone who can reach the app can read the logs.
- **The filters always protect the logs.** The page itself, without logs, is public unless you call
  `EnableAuthorizationOnAppRoutes`.
- **Logs are untrusted.** Anyone who can make your app log something can put text in it. The page has to show that text
  as text. Markup or script from a log that runs in the browser is a vulnerability: please report it.
- **Serilog UI only reads.** It has no way to change or delete logs. A text search in MongoDB creates
  an index, if there is none.

[docs/security.md](docs/security.md) describes the filters and has a checklist for going live.
