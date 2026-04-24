using ApiKolossusSankhya.Services;
using Xunit;

namespace ApiKolossusSankhya.Tests;

public class NomeadorArquivoTests
{
    [Fact]
    public void Gerar_usa_extensao_do_filename_original()
    {
        var nomeador = new NomeadorArquivo();
        var agora = new DateTime(2026, 4, 24, 15, 30, 22);

        var resultado = nomeador.Gerar("meuarquivo.XML", agora);

        Assert.EndsWith(".xml", resultado.NomeFinal);
        Assert.StartsWith("20260424_153022_", resultado.NomeFinal);
    }

    [Fact]
    public void Gerar_inclui_uuid_de_8_caracteres_antes_da_extensao()
    {
        var nomeador = new NomeadorArquivo();
        var agora = new DateTime(2026, 4, 24, 15, 30, 22);

        var resultado = nomeador.Gerar("arquivo.zip", agora);

        // formato: yyyyMMdd_HHmmss_XXXXXXXX.ext
        var partes = resultado.NomeFinal.Split('_');
        Assert.Equal(3, partes.Length);
        var hashComExtensao = partes[2];
        var hash = hashComExtensao.Substring(0, hashComExtensao.IndexOf('.'));
        Assert.Equal(8, hash.Length);
    }

    [Fact]
    public void Gerar_produz_nomes_diferentes_para_mesmo_timestamp()
    {
        var nomeador = new NomeadorArquivo();
        var agora = new DateTime(2026, 4, 24, 15, 30, 22);

        var a = nomeador.Gerar("arq.zip", agora);
        var b = nomeador.Gerar("arq.zip", agora);

        Assert.NotEqual(a.NomeFinal, b.NomeFinal);
        Assert.NotEqual(a.IdRecebimento, b.IdRecebimento);
    }

    [Fact]
    public void Gerar_idRecebimento_e_guid_completo()
    {
        var nomeador = new NomeadorArquivo();
        var resultado = nomeador.Gerar("arq.xml", DateTime.Now);

        Assert.True(Guid.TryParse(resultado.IdRecebimento, out _));
    }

    [Theory]
    [InlineData("arquivo.XML", ".xml")]
    [InlineData("arquivo.Zip", ".zip")]
    [InlineData("ARQUIVO.XML", ".xml")]
    public void Gerar_normaliza_extensao_para_minuscula(string entrada, string extensaoEsperada)
    {
        var nomeador = new NomeadorArquivo();
        var resultado = nomeador.Gerar(entrada, new DateTime(2026, 4, 24));
        Assert.EndsWith(extensaoEsperada, resultado.NomeFinal);
    }

    [Fact]
    public void Gerar_retorna_extensao_vazia_se_filename_sem_ponto()
    {
        var nomeador = new NomeadorArquivo();
        var resultado = nomeador.Gerar("semextensao", new DateTime(2026, 4, 24));
        Assert.Equal("", resultado.Extensao);
    }

    [Fact]
    public void Gerar_extrai_extensao_sem_considerar_pasta()
    {
        var nomeador = new NomeadorArquivo();
        var resultado = nomeador.Gerar("algum/caminho/arq.xml", new DateTime(2026, 4, 24));
        Assert.Equal(".xml", resultado.Extensao);
    }
}
