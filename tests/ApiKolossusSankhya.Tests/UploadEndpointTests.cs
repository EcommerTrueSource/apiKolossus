using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using ApiKolossusSankhya.Tests.TestFixtures;
using Xunit;

namespace ApiKolossusSankhya.Tests;

public class UploadEndpointTests : IClassFixture<ApiFixture>
{
    private readonly ApiFixture _fixture;

    public UploadEndpointTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    private HttpClient ClienteAutenticado()
    {
        var c = _fixture.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ApiFixture.Token);
        return c;
    }

    private static MultipartFormDataContent Form(
        byte[] conteudo,
        string filename,
        string? destino = null,
        string? metadata = null,
        bool incluirFile = true)
    {
        var form = new MultipartFormDataContent();
        if (incluirFile)
        {
            var fileContent = new ByteArrayContent(conteudo);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(fileContent, "file", filename);
        }
        if (destino != null)
            form.Add(new StringContent(destino), "destino");
        if (metadata != null)
            form.Add(new StringContent(metadata, Encoding.UTF8, "application/json"), "metadata");
        return form;
    }

    [Fact]
    public async Task Upload_sem_authorization_retorna_401()
    {
        using var client = _fixture.CreateClient();
        using var resp = await client.PostAsync("/api/arquivos", Form(new byte[] { 1 }, "a.xml"));
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Upload_com_token_errado_retorna_401()
    {
        using var client = _fixture.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "errado");
        using var resp = await client.PostAsync("/api/arquivos", Form(new byte[] { 1 }, "a.xml"));
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Upload_sem_campo_file_retorna_400()
    {
        using var client = ClienteAutenticado();
        using var resp = await client.PostAsync("/api/arquivos", Form(Array.Empty<byte>(), "a.xml", incluirFile: false));
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<ErroResponse>();
        Assert.Equal("FILE_AUSENTE", body!.codigo);
    }

    [Fact]
    public async Task Upload_com_extensao_invalida_retorna_415()
    {
        using var client = ClienteAutenticado();
        using var resp = await client.PostAsync("/api/arquivos", Form(new byte[] { 1 }, "malware.exe"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<ErroResponse>();
        Assert.Equal("EXTENSAO_INVALIDA", body!.codigo);
    }

    [Fact]
    public async Task Upload_com_arquivo_acima_do_limite_retorna_413_com_corpo_json()
    {
        using var client = ClienteAutenticado();
        // Fixture: MaxFileSizeMB=1, Kestrel aceita ate ~2MB (maxBytesComFolga).
        // 1.5MB fica entre os dois limites: passa pelo Kestrel, falha no check app-level.
        var medio = new byte[(long)(1.5 * 1024 * 1024)];
        using var resp = await client.PostAsync("/api/arquivos", Form(medio, "medio.xml"));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<ErroResponse>();
        Assert.Equal("FILE_MUITO_GRANDE", body!.codigo);
    }

    [Fact]
    public async Task Upload_com_destino_invalido_retorna_400()
    {
        using var client = ClienteAutenticado();
        using var resp = await client.PostAsync("/api/arquivos", Form(new byte[] { 1 }, "a.xml", destino: "NAO_EXISTE"));
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<ErroResponse>();
        Assert.Equal("DESTINO_INVALIDO", body!.codigo);
    }

    [Fact]
    public async Task Upload_feliz_xml_salva_arquivo_e_retorna_200()
    {
        using var client = ClienteAutenticado();
        var conteudo = Encoding.UTF8.GetBytes("<cte>teste</cte>");
        using var resp = await client.PostAsync("/api/arquivos", Form(conteudo, "cte.xml", destino: "PROD"));

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<OkResponse>();
        Assert.NotNull(body);
        Assert.True(body!.recebido);
        Assert.Equal("PROD", body.destino);
        Assert.Equal(conteudo.Length, body.tamanho_bytes);
        Assert.True(Guid.TryParse(body.id_recebimento, out _));

        var caminho = Path.Combine(_fixture.PastaProd, body.arquivo);
        Assert.True(File.Exists(caminho));
        Assert.Equal(conteudo, await File.ReadAllBytesAsync(caminho));
    }

    [Fact]
    public async Task Upload_zip_com_xmls_extrai_e_retorna_lista()
    {
        using var client = ClienteAutenticado();
        var zipBytes = TestFixtures.ZipBuilder.Build(
            ("nfe1.xml", System.Text.Encoding.UTF8.GetBytes("<a/>")),
            ("nfe2.xml", System.Text.Encoding.UTF8.GetBytes("<b/>")));
        using var resp = await client.PostAsync("/api/arquivos", Form(zipBytes, "lote.zip", destino: "PROD"));

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<OkResponseLote>();
        Assert.True(body!.recebido);
        Assert.Equal("PROD", body.destino);
        Assert.Equal(2, body.quantidade);
        Assert.Equal(2, body.arquivos.Length);
        var nomes = body.arquivos.Select(a => a.nome).OrderBy(n => n).ToArray();
        Assert.Equal(new[] { "nfe1.xml", "nfe2.xml" }, nomes);
        Assert.True(File.Exists(Path.Combine(_fixture.PastaProd, "nfe1.xml")));
        Assert.True(File.Exists(Path.Combine(_fixture.PastaProd, "nfe2.xml")));
    }

    [Fact]
    public async Task Upload_zip_invalido_retorna_400_ZIP_INVALIDO()
    {
        using var client = ClienteAutenticado();
        var bytes = new byte[] { 0x50, 0x4B, 0x03, 0x04, 0xFF, 0xFF };
        using var resp = await client.PostAsync("/api/arquivos", Form(bytes, "ruim.zip", destino: "PROD"));

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<ErroResponse>();
        Assert.Equal("ZIP_INVALIDO", body!.codigo);
    }

    [Fact]
    public async Task Upload_zip_sem_xml_retorna_400_ZIP_VAZIO()
    {
        using var client = ClienteAutenticado();
        var zipBytes = TestFixtures.ZipBuilder.Build(("readme.txt", System.Text.Encoding.UTF8.GetBytes("nada")));
        using var resp = await client.PostAsync("/api/arquivos", Form(zipBytes, "vazio.zip", destino: "PROD"));

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<ErroResponse>();
        Assert.Equal("ZIP_VAZIO", body!.codigo);
    }

    [Fact]
    public async Task Upload_zip_com_path_traversal_retorna_400_ZIP_PATH_INVALIDO()
    {
        using var client = ClienteAutenticado();
        var zipBytes = TestFixtures.ZipBuilder.Build(("../../../tmp/evil.xml", System.Text.Encoding.UTF8.GetBytes("<x/>")));
        using var resp = await client.PostAsync("/api/arquivos", Form(zipBytes, "evil.zip", destino: "PROD"));

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<ErroResponse>();
        Assert.Equal("ZIP_PATH_INVALIDO", body!.codigo);
    }

    [Fact]
    public async Task Upload_com_metadata_aceita_e_ignora()
    {
        using var client = ClienteAutenticado();
        var meta = "{\"origem\":\"JOB\",\"qualquer\":123}";
        using var resp = await client.PostAsync(
            "/api/arquivos",
            Form(new byte[] { 1, 2, 3 }, "a.xml", destino: "PROD", metadata: meta));

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    [Fact]
    public async Task Upload_sem_destino_usa_padrao()
    {
        using var client = ClienteAutenticado();
        using var resp = await client.PostAsync("/api/arquivos", Form(new byte[] { 1 }, "a.xml"));

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<OkResponse>();
        Assert.Equal("PROD", body!.destino);
    }

    [Fact]
    public async Task Upload_com_header_X_Destino_usa_header_quando_campo_ausente()
    {
        using var client = ClienteAutenticado();
        var form = Form(new byte[] { 1 }, "a.xml");
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/arquivos") { Content = form };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiFixture.Token);
        req.Headers.Add("X-Destino", "HMLG");

        using var resp = await client.SendAsync(req);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<OkResponse>();
        Assert.Equal("HMLG", body!.destino);
    }

    [Fact]
    public async Task Upload_campo_destino_prevalece_sobre_header_X_Destino()
    {
        using var client = ClienteAutenticado();
        var form = Form(new byte[] { 1 }, "a.xml", destino: "PROD");
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/arquivos") { Content = form };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiFixture.Token);
        req.Headers.Add("X-Destino", "HMLG");

        using var resp = await client.SendAsync(req);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<OkResponse>();
        Assert.Equal("PROD", body!.destino);
    }

    private sealed record OkResponse(bool recebido, string arquivo, string destino, long tamanho_bytes, string id_recebimento);
    private sealed record ErroResponse(string erro, string codigo);
    private sealed record OkResponseLote(bool recebido, string destino, int quantidade, ArquivoItem[] arquivos, string id_recebimento);
    private sealed record ArquivoItem(string nome, long tamanho_bytes);
}
