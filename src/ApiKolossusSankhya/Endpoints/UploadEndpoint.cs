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
            ProcessadorZip processadorZip,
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

            var ipOrigem = req.HttpContext.Connection.RemoteIpAddress?.ToString();

            if (extensao == ".zip")
            {
                var idRecebimento = Guid.NewGuid().ToString("D");
                try
                {
                    await using var stream = file.OpenReadStream();
                    var resultado = await processadorZip.ProcessarAsync(stream, destinoResolvido, idRecebimento, ct);

                    log.LogInformation(
                        "Lote zip recebido. Destino={Destino} Quantidade={Qtd} IdRecebimento={Id} IpOrigem={Ip}",
                        resultado.DestinoChave, resultado.Arquivos.Count, resultado.IdRecebimento, ipOrigem);

                    return Results.Ok(new
                    {
                        recebido = true,
                        destino = resultado.DestinoChave,
                        id_recebimento = resultado.IdRecebimento,
                        quantidade = resultado.Arquivos.Count,
                        arquivos = resultado.Arquivos.Select(a => new { nome = a.NomeFinal, tamanho_bytes = a.TamanhoBytes }).ToArray()
                    });
                }
                catch (ZipInvalidoException ex)
                {
                    log.LogWarning(ex, "Zip invalido. IdRecebimento={Id}", idRecebimento);
                    return Results.BadRequest(new { erro = "Arquivo zip invalido ou corrompido", codigo = "ZIP_INVALIDO" });
                }
                catch (ZipMuitosArquivosException ex)
                {
                    log.LogWarning(ex, "Zip excede MaxArquivos. IdRecebimento={Id}", idRecebimento);
                    return Results.BadRequest(new { erro = ex.Message, codigo = "ZIP_MUITOS_ARQUIVOS" });
                }
                catch (ZipMuitoGrandeException ex)
                {
                    log.LogWarning(ex, "Zip excede MaxBytesDescompactados. IdRecebimento={Id}", idRecebimento);
                    return Results.BadRequest(new { erro = ex.Message, codigo = "ZIP_MUITO_GRANDE_DESCOMPACTADO" });
                }
                catch (ZipPathInvalidoException ex)
                {
                    log.LogWarning(ex, "Zip-slip detectado. IdRecebimento={Id}", idRecebimento);
                    return Results.BadRequest(new { erro = "Zip contem entry com path invalido", codigo = "ZIP_PATH_INVALIDO" });
                }
                catch (ZipVazioException ex)
                {
                    log.LogWarning(ex, "Zip sem XML. IdRecebimento={Id}", idRecebimento);
                    return Results.BadRequest(new { erro = "Zip nao contem nenhum arquivo .xml", codigo = "ZIP_VAZIO" });
                }
                catch (Exception ex)
                {
                    log.LogError(ex, "Erro ao processar zip. IdRecebimento={Id}", idRecebimento);
                    return Results.Json(
                        new { erro = "Erro ao processar zip", codigo = "ERRO_IO", id_recebimento = idRecebimento },
                        statusCode: StatusCodes.Status500InternalServerError);
                }
            }

            try
            {
                await using var stream = file.OpenReadStream();
                var resultado = await armaz.GravarAsync(destinoResolvido, stream, file.FileName, ct);

                log.LogInformation(
                    "Arquivo recebido. Destino={Destino} Arquivo={Arquivo} Tamanho={Tamanho} IdRecebimento={Id} IpOrigem={Ip}",
                    resultado.DestinoChave, resultado.NomeFinal, resultado.TamanhoBytes, resultado.IdRecebimento, ipOrigem);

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
