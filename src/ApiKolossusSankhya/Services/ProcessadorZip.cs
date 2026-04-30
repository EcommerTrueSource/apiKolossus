using System.IO.Compression;
using ApiKolossusSankhya.Config;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiKolossusSankhya.Services;

public sealed record ResultadoLote(
    string IdRecebimento,
    string DestinoChave,
    IReadOnlyList<ArquivoGravado> Arquivos);

public sealed class ZipInvalidoException : Exception
{
    public ZipInvalidoException(string msg, Exception? inner = null) : base(msg, inner) { }
}
public sealed class ZipMuitosArquivosException : Exception
{
    public ZipMuitosArquivosException(string msg) : base(msg) { }
}
public sealed class ZipMuitoGrandeException : Exception
{
    public ZipMuitoGrandeException(string msg) : base(msg) { }
}
public sealed class ZipPathInvalidoException : Exception
{
    public ZipPathInvalidoException(string msg) : base(msg) { }
}
public sealed class ZipVazioException : Exception
{
    public ZipVazioException(string msg) : base(msg) { }
}

public sealed class ProcessadorZip
{
    private readonly StorageOptions _storage;
    private readonly ArmazenamentoArquivos _armaz;
    private readonly ILogger<ProcessadorZip> _log;

    public ProcessadorZip(
        IOptions<ApiOptions> opts,
        ArmazenamentoArquivos armaz,
        ILogger<ProcessadorZip> log)
    {
        _storage = opts.Value.Storage;
        _armaz = armaz;
        _log = log;
    }

    public async Task<ResultadoLote> ProcessarAsync(
        Stream zipStream,
        string chaveDestino,
        string idRecebimento,
        CancellationToken ct = default)
    {
        var pastaDestino = _armaz.ResolverPastaDestino(chaveDestino);

        ZipArchive archive;
        try
        {
            archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException ex)
        {
            throw new ZipInvalidoException("Arquivo zip invalido ou corrompido", ex);
        }

        List<ArquivoGravado> arquivos;
        using (archive)
        {
            // Filtra entries (ignora diretorios)
            var entriesArquivo = archive.Entries
                .Where(e => !string.IsNullOrEmpty(Path.GetFileName(e.FullName)))
                .ToList();

            // Validacao: numero de entries
            if (entriesArquivo.Count > _storage.Zip.MaxArquivos)
                throw new ZipMuitosArquivosException(
                    $"Zip contem {entriesArquivo.Count} arquivos, limite e {_storage.Zip.MaxArquivos}");

            // Validacao: tamanho total descompactado
            var totalDescompactado = entriesArquivo.Sum(e => e.Length);
            if (totalDescompactado > _storage.Zip.MaxBytesDescompactados)
                throw new ZipMuitoGrandeException(
                    $"Zip descompactado teria {totalDescompactado} bytes, limite e {_storage.Zip.MaxBytesDescompactados}");

            // Validacao zip-slip
            foreach (var entry in entriesArquivo)
            {
                if (entry.FullName.Contains(".."))
                    throw new ZipPathInvalidoException($"Entry com path invalido (zip-slip): {entry.FullName}");
            }

            // Filtra so XMLs
            var entriesXml = new List<ZipArchiveEntry>();
            foreach (var entry in entriesArquivo)
            {
                if (string.Equals(Path.GetExtension(entry.FullName), ".xml", StringComparison.OrdinalIgnoreCase))
                    entriesXml.Add(entry);
                else
                    _log.LogWarning("Ignorando entry nao-XML: {Nome}", entry.FullName);
            }

            if (entriesXml.Count == 0)
                throw new ZipVazioException("Zip nao contem nenhum arquivo .xml");

            // Extrai diretamente no destino com rollback em caso de falha
            var copiados = new List<string>();
            try
            {
                arquivos = new List<ArquivoGravado>(entriesXml.Count);
                foreach (var entry in entriesXml)
                {
                    var nomeOriginal = Path.GetFileName(entry.FullName);
                    await using var entryStream = entry.Open();
                    var copiado = await _armaz.CopiarPreservandoNomeAsync(pastaDestino, entryStream, nomeOriginal, ct);
                    copiados.Add(Path.Combine(pastaDestino, copiado.NomeFinal));
                    arquivos.Add(copiado);
                }
            }
            catch
            {
                foreach (var c in copiados)
                {
                    try { if (File.Exists(c)) File.Delete(c); }
                    catch (Exception cleanupEx)
                    {
                        _log.LogWarning(cleanupEx, "Falha ao remover arquivo durante rollback: {Caminho}", c);
                    }
                }
                throw;
            }
        }

        return new ResultadoLote(idRecebimento, chaveDestino, arquivos);
    }
}
