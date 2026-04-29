using ApiKolossusSankhya.Config;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiKolossusSankhya.Services;

public sealed record ResultadoGravacao(
    string DestinoChave,
    string CaminhoCompleto,
    string NomeFinal,
    long TamanhoBytes,
    string IdRecebimento);

public sealed record ArquivoGravado(string NomeFinal, long TamanhoBytes);

public class ArmazenamentoArquivos
{
    private readonly StorageOptions _storage;
    private readonly NomeadorArquivo _nomeador;
    private readonly ILogger<ArmazenamentoArquivos> _log;

    public ArmazenamentoArquivos(
        IOptions<ApiOptions> opts,
        NomeadorArquivo nomeador,
        ILogger<ArmazenamentoArquivos> log)
    {
        _storage = opts.Value.Storage;
        _nomeador = nomeador;
        _log = log;
    }

    public string ResolverDestino(string? campoMultipart, string? headerXDestino)
    {
        if (!string.IsNullOrWhiteSpace(campoMultipart)) return campoMultipart.Trim();
        if (!string.IsNullOrWhiteSpace(headerXDestino)) return headerXDestino.Trim();
        return _storage.DestinoPadrao;
    }

    public bool DestinoExiste(string chave) => _storage.Destinos.ContainsKey(chave);

    public string ResolverPastaDestino(string chave)
    {
        if (!_storage.Destinos.TryGetValue(chave, out var pasta))
            throw new KeyNotFoundException($"Destino '{chave}' nao configurado");
        return pasta;
    }

    public virtual async Task<ArquivoGravado> CopiarPreservandoNomeAsync(
        string pastaDestino,
        string caminhoOrigem,
        string nomeDesejado,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(pastaDestino);

        var baseSemExt = Path.GetFileNameWithoutExtension(nomeDesejado);
        var ext = Path.GetExtension(nomeDesejado);
        var candidato = nomeDesejado;

        for (int tentativa = 1; tentativa <= 1000; tentativa++)
        {
            var caminhoFinal = Path.Combine(pastaDestino, candidato);

            // Tentativa atomica de criar o arquivo no destino
            FileStream? dest = null;
            try
            {
                dest = new FileStream(
                    caminhoFinal, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    bufferSize: 81920, useAsync: true);
            }
            catch (IOException) when (File.Exists(caminhoFinal))
            {
                candidato = $"{baseSemExt}_{tentativa + 1}{ext}";
                continue;
            }

            // Aqui temos posse do arquivo recem-criado: copia + cleanup em caso de falha
            try
            {
                await using (dest)
                {
                    await using var src = new FileStream(
                        caminhoOrigem, FileMode.Open, FileAccess.Read, FileShare.Read,
                        bufferSize: 81920, useAsync: true);
                    await src.CopyToAsync(dest, 81920, ct);
                    return new ArquivoGravado(candidato, dest.Length);
                }
            }
            catch
            {
                try { if (File.Exists(caminhoFinal)) File.Delete(caminhoFinal); }
                catch (Exception cleanupEx)
                {
                    _log.LogWarning(cleanupEx, "Falha ao remover arquivo parcial: {Caminho}", caminhoFinal);
                }
                throw;
            }
        }

        throw new IOException($"Nao foi possivel resolver colisao de nome para '{nomeDesejado}' apos 1000 tentativas");
    }

    public async Task<ResultadoGravacao> GravarAsync(
        string chaveDestino,
        Stream conteudo,
        string filenameOriginal,
        CancellationToken ct = default)
    {
        if (!_storage.Destinos.TryGetValue(chaveDestino, out var pasta))
            throw new KeyNotFoundException($"Destino '{chaveDestino}' nao configurado");

        Directory.CreateDirectory(pasta);

        var nome = _nomeador.Gerar(filenameOriginal, DateTime.Now);
        var caminhoCompleto = Path.Combine(pasta, nome.NomeFinal);

        long tamanho;
        try
        {
            await using var destino = new FileStream(
                caminhoCompleto, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 81920, useAsync: true);
            await conteudo.CopyToAsync(destino, 81920, ct);
            tamanho = destino.Length;
        }
        catch
        {
            try { if (File.Exists(caminhoCompleto)) File.Delete(caminhoCompleto); }
            catch (Exception cleanupEx)
            {
                _log.LogWarning(cleanupEx, "Falha ao remover arquivo parcial: {Caminho}", caminhoCompleto);
            }
            throw;
        }

        return new ResultadoGravacao(chaveDestino, caminhoCompleto, nome.NomeFinal, tamanho, nome.IdRecebimento);
    }

    public Dictionary<string, string> VerificarSaudeDestinos()
    {
        var resultado = new Dictionary<string, string>();
        foreach (var (chave, pasta) in _storage.Destinos)
        {
            try
            {
                Directory.CreateDirectory(pasta);
                var sonda = Path.Combine(pasta, $".healthcheck-{Guid.NewGuid():N}");
                File.WriteAllBytes(sonda, Array.Empty<byte>());
                File.Delete(sonda);
                resultado[chave] = "ok";
            }
            catch (Exception ex)
            {
                resultado[chave] = $"erro: {ex.Message}";
            }
        }
        return resultado;
    }
}
