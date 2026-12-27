using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace Serilog.Ui.Web.Authorization.Filters;

internal class BasicAuthServiceByConfiguration(IConfiguration configuration) : IBasicAuthenticationService
{
    private readonly string? _userName = configuration["SerilogUi:UserName"];
    private readonly string? _password = configuration["SerilogUi:Password"];

    public Task<bool> CanAccessAsync(AuthenticationHeaderValue basicHeader)
    {
        var header = basicHeader.Parameter;

        return Task.FromResult(EvaluateAuthResult(header));
    }

    private bool EvaluateAuthResult(string? header)
    {
        var tokens = ExtractAuthenticationTokens(header);
        return tokens is var (userName, password) && userName == _userName && password == _password;
    }

    private static (string userName, string password)? ExtractAuthenticationTokens(string? authValues)
    {
        var encoded = authValues ?? string.Empty;
        var bytes = new byte[encoded.Length];
        if (!Convert.TryFromBase64String(encoded, bytes, out var length))
        {
            return null;
        }

        // RFC 7617: the user-id cannot contain a colon, the password can
        var parts = Encoding.UTF8.GetString(bytes, 0, length).Split(':', 2);
        return parts.Length == 2 ? (parts[0], parts[1]) : null;
    }
}