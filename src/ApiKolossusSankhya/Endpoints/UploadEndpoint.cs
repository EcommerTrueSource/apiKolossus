using ApiKolossusSankhya.Config;
using ApiKolossusSankhya.Services;
using Microsoft.Extensions.Options;

namespace ApiKolossusSankhya.Endpoints;

public static class UploadEndpoint
{
    public static void MapUpload(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/arquivos", async (
            HttpRequest req,
            ArmazenamentoArquivos armaz,
            IOptions<ApiOptions> opts,
            ILogger<Program> log,
            CancellationToken ct) =>
        {
            if (!req.HasFormContentType)
            {
                return Results.BadRequest(new { erro = "Content-Type deve ser multipart/form-data", codigo = "CONTENT_TYPE_INVALIDO" });
            }

            IFormCollection form;
            try
            {
                form = await req.ReadFormAsync(ct);
            }
            catch (InvalidDataException)
            {
                return Results.BadRequest(new { erro = "Campo 'file' obrigatorio", codigo = "FILE_AUSENTE" });
            }

            var file = form.Files.GetFile("file");
            if (file is null || file.Length == 0)
            {
                return Results.BadRequest(new { erro = "Campo 'file' obrigatorio", codigo = "FILE_AUSENTE" });
            }

            var storage = opts.Value.Storage;
            if (file.Length > storage.MaxFileSizeBytes)
            {
                return Results.Json(
                    new { erro = $"Arquivo excede o limite de {storage.MaxFileSizeMB}MB", codigo = "FILE_MUITO_GRANDE" },
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            var extensao = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!storage.ExtensoesPermitidas.Contains(extensao, StringComparer.OrdinalIgnoreCase))
            {
                return Results.Json(
                    new { erro = $"Extensao '{extensao}' nao permitida", codigo = "EXTENSAO_INVALIDA" },
                    statusCode: StatusCodes.Status415UnsupportedMediaType);
            }

            string? destinoHeader = req.Headers.TryGetValue("X-Destino", out var v) ? v.ToString() : null;
            string? destinoCampo = form.TryGetValue("destino", out var vd) ? vd.ToString() : null;
            var destinoResolvido = armaz.ResolverDestino(destinoCampo, destinoHeader);

            if (string.IsNullOrWhiteSpace(destinoResolvido) || !armaz.DestinoExiste(destinoResolvido))
            {
                return Results.BadRequest(new { erro = $"Destino '{destinoResolvido}' nao configurado", codigo = "DESTINO_INVALIDO" });
            }

            try
            {
                await using var stream = file.OpenReadStream();
                var resultado = await armaz.GravarAsync(destinoResolvido, stream, file.FileName, ct);

                log.LogInformation(
                    "Arquivo recebido. Destino={Destino} Arquivo={Arquivo} Tamanho={Tamanho} IdRecebimento={Id} IpOrigem={Ip}",
                    resultado.DestinoChave, resultado.NomeFinal, resultado.TamanhoBytes, resultado.IdRecebimento,
                    req.HttpContext.Connection.RemoteIpAddress?.ToString());

                return Results.Ok(new
                {
                    recebido = true,
                    arquivo = resultado.NomeFinal,
                    destino = resultado.DestinoChave,
                    tamanho_bytes = resultado.TamanhoBytes,
                    id_recebimento = resultado.IdRecebimento
                });
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Erro ao gravar arquivo no destino {Destino}", destinoResolvido);
                return Results.Json(
                    new { erro = "Erro ao gravar arquivo", codigo = "ERRO_IO" },
                    statusCode: StatusCodes.Status500InternalServerError);
            }
        })
        .DisableAntiforgery();
    }
}
