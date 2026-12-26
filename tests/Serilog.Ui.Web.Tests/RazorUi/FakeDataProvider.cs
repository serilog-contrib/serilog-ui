using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Serilog.Ui.Core;
using Serilog.Ui.Core.Models;

namespace Serilog.Ui.Web.Tests.RazorUi;

/// <summary>
/// Data provider with canned results that records how it was called.
/// </summary>
internal class FakeDataProvider(string name = "fake") : IDataProvider
{
    private int _callCount;

    public string Name { get; } = name;

    public IEnumerable<LogModel> Logs { get; set; } = [];

    public int Total { get; set; }

    public Exception? Exception { get; set; }

    public TimeSpan Delay { get; set; }

    public FetchLogsQuery? LastQuery { get; private set; }

    public int CallCount => _callCount;

    public async Task<(IEnumerable<LogModel>, int)> FetchDataAsync(FetchLogsQuery queryParams, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _callCount);
        LastQuery = queryParams;

        if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
        if (Exception is not null) throw Exception;

        return (Logs, Total);
    }
}
