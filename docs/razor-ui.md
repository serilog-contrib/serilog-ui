# The Razor UI

Version 5 has a second UI, rendered on the server with static Razor components. The React UI is still the default.

![The Razor UI with a list of logs and the details of an error](../assets/serilog-ui-razor-preview.png)

## Turn it on

```csharp
#pragma warning disable SERILOGUI001 // the Razor UI is experimental
app.UseSerilogUi(options => options.UseRazorUi());
#pragma warning restore SERILOGUI001
```

It is **experimental**: it can still change between previews, and so can this method. That is why the compiler reports
`SERILOGUI001` until you suppress it.

It uses the same address, the same filters and the same providers. Your app does not have to use Razor or Blazor, and
nothing is added to its services.

## What is new

- Time ranges, such as the last 15 minutes or 7 days, that stay relative in the address
- Levels are one click away, in the header and in the list
- One panel with the message, exception and properties of a log, and buttons for the next and previous log
- Live refresh pauses while you read a log or select text in the list
- A layout for phones

## What is different

- CSS and JavaScript that you wrote for the React UI do not match the new markup.
- Filters apply at once. There is no Submit button.
- A log from today shows only its time in the list. The panel shows the full time, with milliseconds.
- Extra columns also show in the list, as text.
- To protect the app from very large logs, a value over a size limit is shown as plain text, without formatting.
- The details of an error show only for local requests in the `Development` environment.

## Browsers

Chrome or Edge 123, Firefox 121, Safari 17.5, or later.
