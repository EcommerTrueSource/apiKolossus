using System.Security.Cryptography;
using System.Text;
using ApiKolossusSankhya.Config;
using Microsoft.Extensions.Options;

namespace ApiKolossusSankhya.Auth;

public sealed class BearerTokenMiddleware
{
    private readonly RequestDelegate _next;
    private readonly byte[] _tokenEsperado;
    private readonly ILogger<BearerTokenMiddleware> _log;

    public BearerTokenMiddleware(
        RequestDelegate next,
        IOptions<ApiOptions> opts,
        ILogger<BearerTokenMiddleware> log)
    {
        _next = next;
        _log = log;
        _tokenEsperado = Encoding.UTF8.GetBytes(opts.Value.Token ?? "");
    }

    public async Task Invoke(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value ?? "";
        if (path.StartsWith("/health", StringComparison.OrdinalIgnoreCase))
        {
            await _next(ctx);
            return;
        }

        var header = ctx.Request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        if (!header.StartsWith(prefix, StringComparison.Ordinal))
        {
            await Negar(ctx, "Authorization ausente ou invalido", "TOKEN_INVALIDO", prefixoTokenParaLog: null);
            return;
        }

        var tokenRecebido = header.Substring(prefix.Length).Trim();
        var bytesRecebido = Encoding.UTF8.GetBytes(tokenRecebido);

        if (bytesRecebido.Length != _tokenEsperado.Length
            || !CryptographicOperations.FixedTimeEquals(bytesRecebido, _tokenEsperado))
        {
            await Negar(ctx, "Token invalido", "TOKEN_INVALIDO",
                prefixoTokenParaLog: tokenRecebido.Length >= 6 ? tokenRecebido.Substring(0, 6) : tokenRecebido);
            return;
        }

        await _next(ctx);
    }

    private async Task Negar(HttpContext ctx, string mensagem, string codigo, string? prefixoTokenParaLog)
    {
        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "desconhecido";
        _log.LogWarning("Auth falhou. IP={Ip} PrefixoToken={Prefixo}", ip, prefixoTokenParaLog ?? "(ausente)");
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        ctx.Response.ContentType = "application/json";
        await ctx.Response.WriteAsync($"{{\"erro\":\"{mensagem}\",\"codigo\":\"{codigo}\"}}");
    }
}

public static class BearerTokenMiddlewareExtensions
{
    public static IApplicationBuilder UseBearerToken(this IApplicationBuilder app)
        => app.UseMiddleware<BearerTokenMiddleware>();
}
