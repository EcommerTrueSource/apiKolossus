using ApiKolossusSankhya.Config;
using ApiKolossusSankhya.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace ApiKolossusSankhya.Tests;

public class ArmazenamentoArquivosTests : IDisposable
{
    private readonly string _tempRoot;

    public ArmazenamentoArquivosTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"kolossus-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true);
    }

    private ArmazenamentoArquivos CriarServico(params (string chave, string pasta)[] destinos)
    {
        var opts = new ApiOptions
        {
            Token = "t",
            Storage = new StorageOptions
            {
                Destinos = destinos.ToDictionary(
                    d => d.chave,
                    d => Path.Combine(_tempRoot, d.pasta)),
                DestinoPadrao = destinos.Length > 0 ? destinos[0].chave : ""
            }
        };
        return new ArmazenamentoArquivos(
            Options.Create(opts),
            new NomeadorArquivo(),
            NullLogger<ArmazenamentoArquivos>.Instance);
    }

    [Fact]
    public async Task GravarAsync_grava_bytes_no_destino_resolvido()
    {
        var svc = CriarServico(("PROD", "prod"));
        var conteudo = new byte[] { 1, 2, 3, 4 };

        using var src = new MemoryStream(conteudo);
        var resultado = await svc.GravarAsync("PROD", src, "teste.xml");

        var caminhoCompleto = Path.Combine(_tempRoot, "prod", resultado.NomeFinal);
        Assert.True(File.Exists(caminhoCompleto));
        Assert.Equal(conteudo, await File.ReadAllBytesAsync(caminhoCompleto));
    }

    [Fact]
    public async Task GravarAsync_cria_pasta_se_nao_existir()
    {
        var svc = CriarServico(("PROD", "nao/existe/ainda"));

        using var src = new MemoryStream(new byte[] { 1 });
        var resultado = await svc.GravarAsync("PROD", src, "x.xml");

        Assert.True(File.Exists(Path.Combine(_tempRoot, "nao/existe/ainda", resultado.NomeFinal)));
    }

    [Fact]
    public async Task GravarAsync_chave_invalida_lanca_KeyNotFoundException()
    {
        var svc = CriarServico(("PROD", "prod"));
        using var src = new MemoryStream(new byte[] { 1 });

        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => svc.GravarAsync("NAO_EXISTE", src, "x.xml"));
    }

    [Fact]
    public async Task GravarAsync_retorna_tamanho_em_bytes()
    {
        var svc = CriarServico(("PROD", "prod"));
        using var src = new MemoryStream(new byte[128]);

        var resultado = await svc.GravarAsync("PROD", src, "x.zip");

        Assert.Equal(128, resultado.TamanhoBytes);
    }

    [Fact]
    public void ResolverDestino_retorna_chave_valida()
    {
        var svc = CriarServico(("PROD", "prod"), ("HMLG", "hmlg"));

        Assert.Equal("PROD", svc.ResolverDestino(campoMultipart: "PROD", headerXDestino: null));
        Assert.Equal("HMLG", svc.ResolverDestino(campoMultipart: "HMLG", headerXDestino: null));
    }

    [Fact]
    public void ResolverDestino_campo_prevalece_sobre_header()
    {
        var svc = CriarServico(("PROD", "prod"), ("HMLG", "hmlg"));

        Assert.Equal("HMLG", svc.ResolverDestino(campoMultipart: "HMLG", headerXDestino: "PROD"));
    }

    [Fact]
    public void ResolverDestino_header_quando_campo_vazio()
    {
        var svc = CriarServico(("PROD", "prod"), ("HMLG", "hmlg"));

        Assert.Equal("HMLG", svc.ResolverDestino(campoMultipart: null, headerXDestino: "HMLG"));
        Assert.Equal("HMLG", svc.ResolverDestino(campoMultipart: "", headerXDestino: "HMLG"));
    }

    [Fact]
    public void ResolverDestino_fallback_para_padrao_quando_ambos_vazios()
    {
        var svc = CriarServico(("PROD", "prod"));

        Assert.Equal("PROD", svc.ResolverDestino(campoMultipart: null, headerXDestino: null));
    }

    [Fact]
    public void VerificarSaudeDestinos_retorna_ok_para_destino_gravavel()
    {
        var svc = CriarServico(("PROD", "prod"));

        var resultado = svc.VerificarSaudeDestinos();

        Assert.Equal("ok", resultado["PROD"]);
    }

    [Fact]
    public async Task GravarAsync_apaga_arquivo_parcial_se_stream_falhar()
    {
        var svc = CriarServico(("PROD", "prod"));
        var streamQuebrado = new StreamQueFalhaAposBytes(10);

        await Assert.ThrowsAsync<IOException>(
            () => svc.GravarAsync("PROD", streamQuebrado, "x.xml"));

        var pasta = Path.Combine(_tempRoot, "prod");
        Assert.True(Directory.Exists(pasta), "Pasta deve ser criada antes da falha do stream");
        Assert.Empty(Directory.GetFiles(pasta));
    }

    private class StreamQueFalhaAposBytes : Stream
    {
        private readonly int _limite;
        private int _lido;
        public StreamQueFalhaAposBytes(int limite) => _limite = limite;
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_lido >= _limite) throw new IOException("quebrou");
            var restante = _limite - _lido;
            var aLer = Math.Min(count, restante);
            for (int i = 0; i < aLer; i++) buffer[offset + i] = 0;
            _lido += aLer;
            return aLer;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _limite * 2;
        public override long Position { get => _lido; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void ResolverPastaDestino_retorna_caminho_da_chave()
    {
        var svc = CriarServico(("PROD", "prod"), ("HMLG", "hmlg"));

        var pasta = svc.ResolverPastaDestino("PROD");

        Assert.Equal(Path.Combine(_tempRoot, "prod"), pasta);
    }

    [Fact]
    public void ResolverPastaDestino_chave_invalida_lanca_KeyNotFoundException()
    {
        var svc = CriarServico(("PROD", "prod"));

        Assert.Throws<KeyNotFoundException>(() => svc.ResolverPastaDestino("NAO_EXISTE"));
    }

    [Fact]
    public async Task CopiarPreservandoNomeAsync_sem_colisao_grava_com_nome_desejado()
    {
        var svc = CriarServico(("PROD", "prod"));
        var pastaProd = Path.Combine(_tempRoot, "prod");
        Directory.CreateDirectory(pastaProd);

        var origem = Path.Combine(_tempRoot, "origem.xml");
        await File.WriteAllBytesAsync(origem, new byte[] { 1, 2, 3, 4, 5 });

        var resultado = await svc.CopiarPreservandoNomeAsync(pastaProd, origem, "nfe.xml");

        Assert.Equal("nfe.xml", resultado.NomeFinal);
        Assert.Equal(5, resultado.TamanhoBytes);
        Assert.True(File.Exists(Path.Combine(pastaProd, "nfe.xml")));
    }

    [Fact]
    public async Task CopiarPreservandoNomeAsync_uma_colisao_usa_sufixo_2()
    {
        var svc = CriarServico(("PROD", "prod"));
        var pasta = Path.Combine(_tempRoot, "prod");
        Directory.CreateDirectory(pasta);
        await File.WriteAllBytesAsync(Path.Combine(pasta, "nfe.xml"), new byte[] { 9 });

        var origem = Path.Combine(_tempRoot, "origem.xml");
        await File.WriteAllBytesAsync(origem, new byte[] { 1, 2, 3 });

        var r = await svc.CopiarPreservandoNomeAsync(pasta, origem, "nfe.xml");

        Assert.Equal("nfe_2.xml", r.NomeFinal);
        Assert.True(File.Exists(Path.Combine(pasta, "nfe_2.xml")));
        Assert.True(File.Exists(Path.Combine(pasta, "nfe.xml")));
    }

    [Fact]
    public async Task CopiarPreservandoNomeAsync_tres_colisoes_usa_sufixo_4()
    {
        var svc = CriarServico(("PROD", "prod"));
        var pasta = Path.Combine(_tempRoot, "prod");
        Directory.CreateDirectory(pasta);
        await File.WriteAllBytesAsync(Path.Combine(pasta, "nfe.xml"),   new byte[] { 9 });
        await File.WriteAllBytesAsync(Path.Combine(pasta, "nfe_2.xml"), new byte[] { 9 });
        await File.WriteAllBytesAsync(Path.Combine(pasta, "nfe_3.xml"), new byte[] { 9 });

        var origem = Path.Combine(_tempRoot, "origem.xml");
        await File.WriteAllBytesAsync(origem, new byte[] { 1 });

        var r = await svc.CopiarPreservandoNomeAsync(pasta, origem, "nfe.xml");

        Assert.Equal("nfe_4.xml", r.NomeFinal);
    }

    [Fact]
    public async Task CopiarPreservandoNomeAsync_sem_extensao_usa_sufixo_apos_nome()
    {
        var svc = CriarServico(("PROD", "prod"));
        var pasta = Path.Combine(_tempRoot, "prod");
        Directory.CreateDirectory(pasta);
        await File.WriteAllBytesAsync(Path.Combine(pasta, "arquivo"), new byte[] { 9 });

        var origem = Path.Combine(_tempRoot, "origem");
        await File.WriteAllBytesAsync(origem, new byte[] { 1 });

        var r = await svc.CopiarPreservandoNomeAsync(pasta, origem, "arquivo");

        Assert.Equal("arquivo_2", r.NomeFinal);
    }
}
