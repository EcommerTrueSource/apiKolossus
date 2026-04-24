namespace ApiKolossusSankhya.Services;

public sealed record NomeGerado(string NomeFinal, string Extensao, string IdRecebimento);

public sealed class NomeadorArquivo
{
    public NomeGerado Gerar(string filenameOriginal, DateTime agora)
    {
        var extensao = ExtrairExtensao(filenameOriginal);
        var guid = Guid.NewGuid();
        var uuid8 = guid.ToString("N").Substring(0, 8);
        var timestamp = agora.ToString("yyyyMMdd_HHmmss");
        var nomeFinal = $"{timestamp}_{uuid8}{extensao}";
        return new NomeGerado(nomeFinal, extensao, guid.ToString());
    }

    private static string ExtrairExtensao(string filename)
    {
        var nomeSo = Path.GetFileName(filename);
        var idx = nomeSo.LastIndexOf('.');
        if (idx < 0) return "";
        return nomeSo.Substring(idx).ToLowerInvariant();
    }
}
