using System.Buffers;
using System.IO.Pipelines;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Serilog.Ui.Web.RazorUi;

internal static class ComponentResponse
{
    // The components use no services. Those of the host stay out of the render: the navigation manager of a Blazor app,
    // for example, throws here, because only its own renderer sets it up.
    private static readonly IServiceProvider NoServices = new ServiceCollection().BuildServiceProvider();

    /// <summary>
    /// Renders a static Razor component as the response. The response is never cached.
    /// When the render fails, the response is as it was before.
    /// </summary>
    /// <param name="context">The current request.</param>
    /// <param name="parameters">An object whose properties are the component parameters.</param>
    /// <param name="statusCode">The response status code.</param>
    public static async Task WriteAsync<T>(HttpContext context, object parameters, int statusCode = 200) where T : IComponent
    {
        try
        {
            await RenderAsync<T>(context, parameters, statusCode);
            await context.Response.BodyWriter.FlushAsync(context.RequestAborted);
        }
        // the client has left: there is nobody to answer
        catch (Exception) when (context.RequestAborted.IsCancellationRequested)
        {
        }
    }

    // HtmlRenderer and not RazorComponentResult: that one needs AddRazorComponents(), which brings antiforgery and
    // Data Protection to every host. Nothing is sent before the flush, so the renderer is gone while the client reads.
    private static async Task RenderAsync<T>(HttpContext context, object parameters, int statusCode) where T : IComponent
    {
        await using var renderer = new HtmlRenderer(NoServices, context.RequestServices.GetRequiredService<ILoggerFactory>());

        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var component = await renderer.RenderComponentAsync<T>(ParameterView.FromDictionary(new RouteValueDictionary(parameters)));

            context.Response.StatusCode = statusCode;
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.Headers.CacheControl = "no-store";
            component.WriteHtmlTo(new Utf8Writer(context.Response.BodyWriter));
        });
    }

    // writes into the buffer of the response: a stream would need synchronous writes, which servers do not allow
    private sealed class Utf8Writer(PipeWriter output) : TextWriter
    {
        // keeps the first half of a character that is split over two writes
        private readonly Encoder _encoder = Encoding.UTF8.GetEncoder();

        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value) => Write([value]);

        public override void Write(string? value) => Write(value.AsSpan());

        public override void Write(char[] buffer, int index, int count) => Write(buffer.AsSpan(index, count));

        public override void Write(ReadOnlySpan<char> buffer) => _encoder.Convert(buffer, output, false, out _, out _);
    }
}
