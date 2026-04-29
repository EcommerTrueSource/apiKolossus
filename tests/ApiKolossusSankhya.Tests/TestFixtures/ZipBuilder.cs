using System.IO.Compression;

namespace ApiKolossusSankhya.Tests.TestFixtures;

public static class ZipBuilder
{
    public static byte[] Build(params (string nome, byte[] conteudo)[] entries)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (nome, conteudo) in entries)
            {
                var entry = archive.CreateEntry(nome, CompressionLevel.NoCompression);
                using var s = entry.Open();
                s.Write(conteudo, 0, conteudo.Length);
            }
        }
        return ms.ToArray();
    }

    public static byte[] BuildBomb(int qtdArquivos, int bytesPorArquivo)
    {
        var entries = new (string, byte[])[qtdArquivos];
        for (int i = 0; i < qtdArquivos; i++)
            entries[i] = ($"f{i}.xml", new byte[bytesPorArquivo]);
        return Build(entries);
    }
}
