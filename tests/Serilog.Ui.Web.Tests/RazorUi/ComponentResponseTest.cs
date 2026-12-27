using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog.Ui.Core;
using Serilog.Ui.Core.Models;
using Serilog.Ui.Web.Extensions;
using Serilog.Ui.Web.RazorUi;
using Serilog.Ui.Web.RazorUi.Components;
using Xunit;

namespace Serilog.Ui.Web.Tests.RazorUi;

[Trait("Ui-RazorUi", "Web")]
public class ComponentResponseTest
{
    private static readonly object Panel = new { Title = "title", TraceId = "id" };

    [Fact]
    public async Task Text_of_any_length_arrives_as_it_is()
    {
        // characters of two UTF-16 code units, at every position a buffer could end at
        var text = "x" + string.Concat(Enumerable.Repeat("\U0001F600é", 50_000));
        var context = Context();

        await ComponentResponse.WriteAsync<ErrorPanel>(context, new { Title = text, TraceId = "id" }, 400);

        context.Response.StatusCode.Should().Be(400);
        context.Response.ContentType.Should().Be("text/html; charset=utf-8");
        context.Response.Headers.CacheControl.ToString().Should().Be("no-store");
        System.Net.WebUtility.HtmlDecode(Body(context)).Should().Contain($"<h2>{text}</h2>");
    }

    [Fact]
    public async Task A_render_that_fails_leaves_the_response_to_the_error_panel()
    {
        var context = Context();

        var render = () => ComponentResponse.WriteAsync<FailingComponent>(context, new { });
        await render.Should().ThrowAsync<InvalidOperationException>().WithMessage("no render");
        context.Response.Headers.Should().BeEmpty();
        await ComponentResponse.WriteAsync<ErrorPanel>(context, Panel, 500);

        context.Response.StatusCode.Should().Be(500);
        Body(context).Should().StartWith("<section class=\"error-panel\"");
    }

    [Fact]
    public async Task A_client_that_leaves_during_the_response_is_no_error()
    {
        var logs = new ErrorLog();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var log = new LogModel { Message = new string('x', 200_000) };
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders().AddProvider(logs);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSerilogUi(options => options.Services.AddSingleton<IDataProvider>(
            new FakeDataProvider { Logs = Enumerable.Repeat(log, 100).ToList(), Total = 100 }));
        await using var app = builder.Build();
        app.Use(async (_, next) =>
        {
            try
            {
                await next();
            }
            finally
            {
                done.TrySetResult();
            }
        });
        app.UseSerilogUi(options => options.UseRazorUi());
        await app.StartAsync();

        using (var client = new TcpClient())
        {
            await client.ConnectAsync("127.0.0.1", new Uri(app.Urls.Single()).Port);
            await client.GetStream().WriteAsync("GET /serilog-ui/ui/logs?entriesPerPage=100 HTTP/1.1\r\nHost: localhost\r\n\r\n"u8.ToArray());
            // far less than the response, so the server is still writing
            (await client.GetStream().ReadAsync(new byte[1000])).Should().BePositive();
            client.LingerState = new LingerOption(true, 0);
        }

        await done.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await app.StopAsync();
        logs.Errors.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failed_write_is_only_ignored_when_the_client_has_left(bool aborted)
    {
        var context = Context();
        context.Response.Body = new BrokenStream();
        context.RequestAborted = new CancellationToken(aborted);

        var write = () => ComponentResponse.WriteAsync<ErrorPanel>(context, Panel);

        if (aborted) await write.Should().NotThrowAsync();
        else await write.Should().ThrowAsync<IOException>();
    }

    private static DefaultHttpContext Context() => new()
    {
        RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider(),
        Response = { Body = new MemoryStream() }
    };

    private static string Body(HttpContext context) => Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());

    private sealed class FailingComponent : ComponentBase
    {
        protected override void OnInitialized() => throw new InvalidOperationException("no render");
    }

    private sealed class BrokenStream : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw new IOException("gone");
    }

    private sealed class ErrorLog : ILoggerProvider, Microsoft.Extensions.Logging.ILogger
    {
        private readonly List<string> _errors = [];

        public string[] Errors
        {
            get { lock (_errors) return [.. _errors]; }
        }

        public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            lock (_errors) _errors.Add($"{formatter(state, exception)} {exception}");
        }

        public void Dispose()
        {
        }
    }
}
