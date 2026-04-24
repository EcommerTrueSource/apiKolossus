using System.Reflection;
using ApiKolossusSankhya.Services;

namespace ApiKolossusSankhya.Endpoints;

public static class HealthEndpoint
{
    public static void MapHealth(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health", (ArmazenamentoArquivos armaz) =>
        {
            var destinos = armaz.VerificarSaudeDestinos();
            var algumFalhou = destinos.Values.Any(v => v != "ok");
            var versao = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0";

            return Results.Ok(new
            {
                status = algumFalhou ? "degraded" : "ok",
                versao,
                destinos
            });
        });
    }
}
