using ApiKolossusSankhya.Config;
using ApiKolossusSankhya.Services;
using ApiKolossusSankhya.Tests.TestFixtures;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Text;
using Xunit;

namespace ApiKolossusSankhya.Tests;

public class ProcessadorZipTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _staging;
    private readonly string _destino;

    public ProcessadorZipTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"kolossus-zip-tests-{Guid.NewGuid():N}");
        _staging = Path.Combine(_tempRoot, "_staging");
        _destino = Path.Combine(_tempRoot, "prod");
        Directory.CreateDirectory(_staging);
        Directory.CreateDirectory(_destino);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true);
    }

    private (ProcessadorZip svc, ArmazenamentoArquivos armaz) Criar(
        int maxArquivos = 1000,
        long maxBytes = 2L * 1024L * 1024L * 1024L)
    {
        var opts = new ApiOptions
        {
            Token = "t",
            Storage = new StorageOptions
            {
                Destinos = new() { ["PROD"] = _destino },
                DestinoPadrao = "PROD",
                PastaIntermediaria = _staging,
                Zip = new ZipOptions { MaxArquivos = maxArquivos, MaxBytesDescompactados = maxBytes }
            }
        };
        var armaz = new ArmazenamentoArquivos(
            Options.Create(opts),
            new NomeadorArquivo(),
            NullLogger<ArmazenamentoArquivos>.Instance);
        var svc = new ProcessadorZip(
            Options.Create(opts),
            armaz,
            NullLogger<ProcessadorZip>.Instance);
        return (svc, armaz);
    }

    [Fact]
    public async Task ProcessarAsync_happy_path_um_xml()
    {
        var (svc, _) = Criar();
        var conteudoXml = Encoding.UTF8.GetBytes("<nfe>1</nfe>");
        var zipBytes = ZipBuilder.Build(("nfe_1.xml", conteudoXml));
        using var stream = new MemoryStream(zipBytes);
        var id = Guid.NewGuid().ToString("D");

        var r = await svc.ProcessarAsync(stream, "PROD", id);

        Assert.Equal(id, r.IdRecebimento);
        Assert.Equal("PROD", r.DestinoChave);
        Assert.Single(r.Arquivos);
        Assert.Equal("nfe_1.xml", r.Arquivos[0].NomeFinal);
        Assert.Equal(conteudoXml.Length, r.Arquivos[0].TamanhoBytes);
        var caminhoFinal = Path.Combine(_destino, "nfe_1.xml");
        Assert.True(File.Exists(caminhoFinal));
        Assert.Equal(conteudoXml, await File.ReadAllBytesAsync(caminhoFinal));
    }

    [Fact]
    public async Task ProcessarAsync_multiplos_xmls_flat()
    {
        var (svc, _) = Criar();
        var bytes = ZipBuilder.Build(
            ("a.xml", Encoding.UTF8.GetBytes("<a/>")),
            ("b.xml", Encoding.UTF8.GetBytes("<b/>")),
            ("c.xml", Encoding.UTF8.GetBytes("<c/>")));
        using var stream = new MemoryStream(bytes);

        var r = await svc.ProcessarAsync(stream, "PROD", Guid.NewGuid().ToString("D"));

        Assert.Equal(3, r.Arquivos.Count);
        Assert.True(File.Exists(Path.Combine(_destino, "a.xml")));
        Assert.True(File.Exists(Path.Combine(_destino, "b.xml")));
        Assert.True(File.Exists(Path.Combine(_destino, "c.xml")));
    }

    [Fact]
    public async Task ProcessarAsync_subpastas_flatten_no_destino()
    {
        var (svc, _) = Criar();
        var bytes = ZipBuilder.Build(
            ("pasta1/x.xml", Encoding.UTF8.GetBytes("<x/>")),
            ("pasta2/sub/y.xml", Encoding.UTF8.GetBytes("<y/>")));
        using var stream = new MemoryStream(bytes);

        var r = await svc.ProcessarAsync(stream, "PROD", Guid.NewGuid().ToString("D"));

        Assert.Equal(2, r.Arquivos.Count);
        Assert.True(File.Exists(Path.Combine(_destino, "x.xml")));
        Assert.True(File.Exists(Path.Combine(_destino, "y.xml")));
        Assert.False(Directory.Exists(Path.Combine(_destino, "pasta1")));
        Assert.False(Directory.Exists(Path.Combine(_destino, "pasta2")));
    }

    [Fact]
    public async Task ProcessarAsync_ignora_entries_nao_xml()
    {
        var (svc, _) = Criar();
        var bytes = ZipBuilder.Build(
            ("nfe.xml", Encoding.UTF8.GetBytes("<nfe/>")),
            ("leia.txt", Encoding.UTF8.GetBytes("texto")),
            ("manifest.json", Encoding.UTF8.GetBytes("{}")));
        using var stream = new MemoryStream(bytes);

        var r = await svc.ProcessarAsync(stream, "PROD", Guid.NewGuid().ToString("D"));

        Assert.Single(r.Arquivos);
        Assert.Equal("nfe.xml", r.Arquivos[0].NomeFinal);
        Assert.False(File.Exists(Path.Combine(_destino, "leia.txt")));
        Assert.False(File.Exists(Path.Combine(_destino, "manifest.json")));
    }

    [Fact]
    public async Task ProcessarAsync_zip_sem_xml_lanca_ZipVazioException()
    {
        var (svc, _) = Criar();
        var bytes = ZipBuilder.Build(
            ("a.pdf", new byte[] { 1, 2 }),
            ("b.txt", new byte[] { 3, 4 }));
        using var stream = new MemoryStream(bytes);

        await Assert.ThrowsAsync<ZipVazioException>(
            () => svc.ProcessarAsync(stream, "PROD", Guid.NewGuid().ToString("D")));
        Assert.Empty(Directory.GetFiles(_destino));
    }

    [Fact]
    public async Task ProcessarAsync_dois_xmls_mesmo_basename_em_pastas_diferentes_aplica_sufixo()
    {
        var (svc, _) = Criar();
        var bytes = ZipBuilder.Build(
            ("pasta1/nfe.xml", Encoding.UTF8.GetBytes("<a/>")),
            ("pasta2/nfe.xml", Encoding.UTF8.GetBytes("<b/>")));
        using var stream = new MemoryStream(bytes);

        var r = await svc.ProcessarAsync(stream, "PROD", Guid.NewGuid().ToString("D"));

        Assert.Equal(2, r.Arquivos.Count);
        var nomes = r.Arquivos.Select(a => a.NomeFinal).ToHashSet();
        Assert.Contains("nfe.xml", nomes);
        Assert.Contains("nfe_2.xml", nomes);
    }

    [Fact]
    public async Task ProcessarAsync_xml_com_nome_que_ja_existe_no_destino_aplica_sufixo()
    {
        var (svc, _) = Criar();
        await File.WriteAllBytesAsync(Path.Combine(_destino, "nfe.xml"), new byte[] { 9 });
        var bytes = ZipBuilder.Build(("nfe.xml", Encoding.UTF8.GetBytes("<novo/>")));
        using var stream = new MemoryStream(bytes);

        var r = await svc.ProcessarAsync(stream, "PROD", Guid.NewGuid().ToString("D"));

        Assert.Single(r.Arquivos);
        Assert.Equal("nfe_2.xml", r.Arquivos[0].NomeFinal);
    }

    [Fact]
    public async Task ProcessarAsync_excede_MaxArquivos_lanca_ZipMuitosArquivosException()
    {
        var (svc, _) = Criar(maxArquivos: 2);
        var bytes = ZipBuilder.Build(
            ("a.xml", new byte[] { 1 }),
            ("b.xml", new byte[] { 2 }),
            ("c.xml", new byte[] { 3 }));
        using var stream = new MemoryStream(bytes);

        await Assert.ThrowsAsync<ZipMuitosArquivosException>(
            () => svc.ProcessarAsync(stream, "PROD", Guid.NewGuid().ToString("D")));
        Assert.Empty(Directory.GetFiles(_destino));
    }

    [Fact]
    public async Task ProcessarAsync_excede_MaxBytesDescompactados_lanca_ZipMuitoGrandeException()
    {
        var (svc, _) = Criar(maxBytes: 1024);
        var bytes = ZipBuilder.BuildBomb(qtdArquivos: 2, bytesPorArquivo: 1024);
        using var stream = new MemoryStream(bytes);

        await Assert.ThrowsAsync<ZipMuitoGrandeException>(
            () => svc.ProcessarAsync(stream, "PROD", Guid.NewGuid().ToString("D")));
        Assert.Empty(Directory.GetFiles(_destino));
    }

    [Fact]
    public async Task ProcessarAsync_entry_com_path_traversal_lanca_ZipPathInvalidoException()
    {
        var (svc, _) = Criar();
        var bytes = ZipBuilder.Build(
            ("../../../tmp/evil.xml", Encoding.UTF8.GetBytes("<evil/>")));
        using var stream = new MemoryStream(bytes);

        await Assert.ThrowsAsync<ZipPathInvalidoException>(
            () => svc.ProcessarAsync(stream, "PROD", Guid.NewGuid().ToString("D")));
        Assert.Empty(Directory.GetFiles(_destino));
    }

    [Fact]
    public async Task ProcessarAsync_zip_corrompido_lanca_ZipInvalidoException()
    {
        var (svc, _) = Criar();
        var bytes = new byte[] { 0x50, 0x4B, 0x03, 0x04, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
        using var stream = new MemoryStream(bytes);

        await Assert.ThrowsAsync<ZipInvalidoException>(
            () => svc.ProcessarAsync(stream, "PROD", Guid.NewGuid().ToString("D")));
    }

    [Fact]
    public async Task ProcessarAsync_sucesso_apaga_staging()
    {
        var (svc, _) = Criar();
        var id = Guid.NewGuid().ToString("D");
        var bytes = ZipBuilder.Build(("a.xml", new byte[] { 1 }));
        using var stream = new MemoryStream(bytes);

        await svc.ProcessarAsync(stream, "PROD", id);

        Assert.False(Directory.Exists(Path.Combine(_staging, id)));
    }

    [Fact]
    public async Task ProcessarAsync_zip_invalido_preserva_staging()
    {
        var (svc, _) = Criar();
        var id = Guid.NewGuid().ToString("D");
        var bytes = new byte[] { 0x50, 0x4B, 0x03, 0x04, 0xFF, 0xFF };
        using var stream = new MemoryStream(bytes);

        await Assert.ThrowsAsync<ZipInvalidoException>(
            () => svc.ProcessarAsync(stream, "PROD", id));

        var pastaStaging = Path.Combine(_staging, id);
        Assert.True(Directory.Exists(pastaStaging));
        Assert.True(File.Exists(Path.Combine(pastaStaging, "original.zip")));
    }

    [Fact]
    public async Task ProcessarAsync_zip_vazio_preserva_staging()
    {
        var (svc, _) = Criar();
        var id = Guid.NewGuid().ToString("D");
        var bytes = ZipBuilder.Build(("a.txt", new byte[] { 1 }));
        using var stream = new MemoryStream(bytes);

        await Assert.ThrowsAsync<ZipVazioException>(
            () => svc.ProcessarAsync(stream, "PROD", id));

        Assert.True(Directory.Exists(Path.Combine(_staging, id)));
    }

    [Fact]
    public async Task ProcessarAsync_falha_no_segundo_copy_faz_rollback()
    {
        var opts = new ApiOptions
        {
            Token = "t",
            Storage = new StorageOptions
            {
                Destinos = new() { ["PROD"] = _destino },
                DestinoPadrao = "PROD",
                PastaIntermediaria = _staging,
                Zip = new ZipOptions()
            }
        };
        var armazComFalha = new ArmazenamentoComFalhaNoSegundo(
            Options.Create(opts), new NomeadorArquivo(),
            NullLogger<ArmazenamentoArquivos>.Instance);
        var svc = new ProcessadorZip(
            Options.Create(opts), armazComFalha, NullLogger<ProcessadorZip>.Instance);

        var id = Guid.NewGuid().ToString("D");
        var bytes = ZipBuilder.Build(
            ("a.xml", Encoding.UTF8.GetBytes("<a/>")),
            ("b.xml", Encoding.UTF8.GetBytes("<b/>")));
        using var stream = new MemoryStream(bytes);

        await Assert.ThrowsAsync<IOException>(
            () => svc.ProcessarAsync(stream, "PROD", id));

        Assert.False(File.Exists(Path.Combine(_destino, "a.xml")));
        Assert.False(File.Exists(Path.Combine(_destino, "b.xml")));
        Assert.True(Directory.Exists(Path.Combine(_staging, id)));
    }

    private sealed class ArmazenamentoComFalhaNoSegundo : ArmazenamentoArquivos
    {
        private int _chamadas;
        public ArmazenamentoComFalhaNoSegundo(
            IOptions<ApiOptions> opts,
            NomeadorArquivo nomeador,
            Microsoft.Extensions.Logging.ILogger<ArmazenamentoArquivos> log) : base(opts, nomeador, log) { }

        public override Task<ArquivoGravado> CopiarPreservandoNomeAsync(
            string pastaDestino, string caminhoOrigem, string nomeDesejado, CancellationToken ct = default)
        {
            _chamadas++;
            if (_chamadas == 2) throw new IOException("falha simulada na segunda copia");
            return base.CopiarPreservandoNomeAsync(pastaDestino, caminhoOrigem, nomeDesejado, ct);
        }
    }
}
