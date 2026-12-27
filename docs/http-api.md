# HTTP API

The page reads the logs from two addresses. You can call them too, for example from a script. The same
[filters](security.md) protect them. A refused request gets a 403.

The addresses below start with the default prefix. `WithRoutePrefix` changes it.

## `GET /serilog-ui/api/keys`

The names of the sources, as a JSON array:

```json
["MsSQL.dbo.Logs", "Payments"]
```

## `GET /serilog-ui/api/logs`

One page of logs.

| Parameter | Meaning | Default |
|---|---|---|
| `page` | The page, starting at 1 | `1` |
| `count` | Logs on a page | `10` |
| `key` | The name of a source | the first source |
| `level` | `Verbose`, `Debug`, `Information`, `Warning`, `Error` or `Fatal` | all |
| `search` | Text to look for | none |
| `startDate`, `endDate` | The period. A date without a time zone is in the time zone of the server. | none |
| `sortOn` | `Timestamp`, `Level` or `Message` | `Timestamp` |
| `sortBy` | `Asc` or `Desc` | `Desc` |

```powershell
Invoke-RestMethod "http://localhost:5000/serilog-ui/api/logs?level=Error&count=20"
```

```json
{
  "logs": [
    {
      "rowNo": 1,
      "level": "Error",
      "message": "Payment failed",
      "timestamp": "2026-12-26T10:00:00Z",
      "properties": "{\"OrderId\":42}",
      "propertyType": "json"
    }
  ],
  "total": 1,
  "count": 20,
  "currentPage": 1
}
```

Fields without a value, such as `exception` here, are left out. A log also has your
[extra columns](extending.md#extra-columns).

When a query fails, the answer is a 500 with [problem details](https://datatracker.ietf.org/doc/html/rfc7807). Only a
local request sees the error itself. For everyone else it is in the log of your app, under the `traceId` of the answer.
