# API Kolossus Sankhya Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a .NET 8 Minimal API that receives XML/ZIP files via multipart/form-data from the Sankhya Kolossus addon, authenticates via Bearer token, and stores the file in an allowlisted disk destination.

**Architecture:** Single ASP.NET Core project + xUnit test project. Configuration-driven destinations (allowlist), no database, streaming file writes to disk. Cross-platform (Linux + Windows) via self-contained publishing.

**Tech Stack:** .NET 8, ASP.NET Core Minimal API, Serilog (console + rolling file), xUnit + WebApplicationFactory, Microsoft.Extensions.Hosting.WindowsServices.

---

## File Map

**Created:**
- `ApiKolossusSankhya.sln` — solution file
- `src/ApiKolossusSankhya/ApiKolossusSankhya.csproj` — main project
- `src/ApiKolossusSankhya/Program.cs` — bootstrap, DI, middleware, endpoints, startup validation
- `src/ApiKolossusSankhya/Config/ApiOptions.cs` — root config bind target
- `src/ApiKolossusSankhya/Config/StorageOptions.cs` — storage sub-config
- `src/ApiKolossusSankhya/Services/ArmazenamentoArquivos.cs` — disk write, naming, per-destination health
- `src/ApiKolossusSankhya/Services/NomeadorArquivo.cs` — pure name generator (easy unit test)
- `src/ApiKolossusSankhya/Auth/BearerTokenMiddleware.cs` — constant-time token check
- `src/ApiKolossusSankhya/Endpoints/UploadEndpoint.cs` — `POST /api/arquivos` handler
- `src/ApiKolossusSankhya/Endpoints/HealthEndpoint.cs` — `GET /health` handler
- `src/ApiKolossusSankhya/appsettings.json` — committed template
- `src/ApiKolossusSankhya/appsettings.Production.json.sample` — committed sample (real one lives on server)
- `tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj`
- `tests/ApiKolossusSankhya.Tests/NomeadorArquivoTests.cs`
- `tests/ApiKolossusSankhya.Tests/ArmazenamentoArquivosTests.cs`
- `tests/ApiKolossusSankhya.Tests/TestFixtures/ApiFixture.cs` — WebApplicationFactory with temp storage
- `tests/ApiKolossusSankhya.Tests/UploadEndpointTests.cs`
- `tests/ApiKolossusSankhya.Tests/HealthEndpointTests.cs`
- `deploy/linux/api-kolossus.service` — systemd unit
- `deploy/windows/install-service.cmd` — sc.exe install script
- `README.md`
- `.gitignore`

---

## Task 1: Scaffold solution, projects, packages

**Files:**
- Create: `.gitignore`, `ApiKolossusSankhya.sln`, `src/ApiKolossusSankhya/ApiKolossusSankhya.csproj`, `tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj`

- [ ] **Step 1: Write `.gitignore`**

Create `.gitignore` at repo root:

```
# .NET
bin/
obj/
out/
dist/
*.user
*.suo

# Logs
logs/
*.log

# Storage (produced at runtime)
storage/

# IDE
.vs/
.vscode/
.idea/

# Local overrides
appsettings.*.json
!appsettings.json
!appsettings.Production.json.sample
```

- [ ] **Step 2: Create solution and empty projects**

Run from repo root:

```bash
dotnet new sln -n ApiKolossusSankhya
dotnet new web -n ApiKolossusSankhya -o src/ApiKolossusSankhya --framework net8.0
dotnet new xunit -n ApiKolossusSankhya.Tests -o tests/ApiKolossusSankhya.Tests --framework net8.0
dotnet sln add src/ApiKolossusSankhya/ApiKolossusSankhya.csproj tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj
dotnet add tests/ApiKolossusSankhya.Tests reference src/ApiKolossusSankhya
```

Expected: two projects created, both added to solution, test project references main.

- [ ] **Step 3: Add NuGet packages**

```bash
dotnet add src/ApiKolossusSankhya package Serilog.AspNetCore --version 8.0.2
dotnet add src/ApiKolossusSankhya package Serilog.Sinks.File --version 5.0.0
dotnet add src/ApiKolossusSankhya package Microsoft.Extensions.Hosting.WindowsServices --version 8.0.0
dotnet add tests/ApiKolossusSankhya.Tests package Microsoft.AspNetCore.Mvc.Testing --version 8.0.10
```

Expected: all `dotnet add package` commands succeed.

- [ ] **Step 4: Make `Program` class public for tests**

Overwrite `src/ApiKolossusSankhya/Program.cs` with this placeholder (will be filled in later tasks):

```csharp
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
app.MapGet("/", () => "API Kolossus Sankhya");
app.Run();

public partial class Program { }
```

The `public partial class Program { }` at the bottom exposes the internal `Program` class to the test project (required by `WebApplicationFactory<Program>`).

- [ ] **Step 5: Verify build**

```bash
dotnet build
```

Expected: `Build succeeded. 0 Error(s)`.

- [ ] **Step 6: Commit**

```bash
git add .gitignore ApiKolossusSankhya.sln src/ tests/
git commit -m "chore: scaffold solution with src and test projects"
```

---

## Task 2: Config options (ApiOptions, StorageOptions)

**Files:**
- Create: `src/ApiKolossusSankhya/Config/ApiOptions.cs`, `src/ApiKolossusSankhya/Config/StorageOptions.cs`

- [ ] **Step 1: Write `StorageOptions.cs`**

```csharp
namespace ApiKolossusSankhya.Config;

public sealed class StorageOptions
{
    public Dictionary<string, string> Destinos { get; set; } = new();
    public string DestinoPadrao { get; set; } = "";
    public int MaxFileSizeMB { get; set; } = 500;
    public string[] ExtensoesPermitidas { get; set; } = new[] { ".xml", ".zip" };

    public long MaxFileSizeBytes => (long)MaxFileSizeMB * 1024L * 1024L;
}
```

- [ ] **Step 2: Write `ApiOptions.cs`**

```csharp
namespace ApiKolossusSankhya.Config;

public sealed class ApiOptions
{
    public const string SectionName = "Api";

    public string Token { get; set; } = "";
    public StorageOptions Storage { get; set; } = new();
    public LoggingOptions Logging { get; set; } = new();
}

public sealed class LoggingOptions
{
    public string Path { get; set; } = "./logs";
}
```

- [ ] **Step 3: Verify build**

```bash
dotnet build
```

Expected: build succeeds. No test for pure POCOs — the `Options` binding is validated at startup in Task 9.

- [ ] **Step 4: Commit**

```bash
git add src/ApiKolossusSankhya/Config/
git commit -m "feat: add ApiOptions and StorageOptions config models"
```

---

## Task 3: NomeadorArquivo (pure name generation)

Naming lives in its own tiny class so it can be unit-tested without touching disk.

**Files:**
- Create: `src/ApiKolossusSankhya/Services/NomeadorArquivo.cs`
- Test: `tests/ApiKolossusSankhya.Tests/NomeadorArquivoTests.cs`

- [ ] **Step 1: Write failing tests**

`tests/ApiKolossusSankhya.Tests/NomeadorArquivoTests.cs`:

```csharp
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
```

- [ ] **Step 2: Run tests — expect failures**

```bash
dotnet test tests/ApiKolossusSankhya.Tests --filter FullyQualifiedName~NomeadorArquivoTests
```

Expected: fails with `The type or namespace name 'NomeadorArquivo' could not be found`.

- [ ] **Step 3: Implement `NomeadorArquivo.cs`**

`src/ApiKolossusSankhya/Services/NomeadorArquivo.cs`:

```csharp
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
```

- [ ] **Step 4: Run tests — expect pass**

```bash
dotnet test tests/ApiKolossusSankhya.Tests --filter FullyQualifiedName~NomeadorArquivoTests
```

Expected: all 8 tests pass.

- [ ] **Step 5: Commit**

```bash
git add src/ApiKolossusSankhya/Services/NomeadorArquivo.cs tests/ApiKolossusSankhya.Tests/NomeadorArquivoTests.cs
git commit -m "feat: add NomeadorArquivo with unit tests"
```

---

## Task 4: ArmazenamentoArquivos (disk write + health)

**Files:**
- Create: `src/ApiKolossusSankhya/Services/ArmazenamentoArquivos.cs`
- Test: `tests/ApiKolossusSankhya.Tests/ArmazenamentoArquivosTests.cs`

- [ ] **Step 1: Write failing tests**

`tests/ApiKolossusSankhya.Tests/ArmazenamentoArquivosTests.cs`:

```csharp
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
        if (Directory.Exists(pasta))
        {
            Assert.Empty(Directory.GetFiles(pasta));
        }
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
}
```

- [ ] **Step 2: Run tests — expect failure**

```bash
dotnet test tests/ApiKolossusSankhya.Tests --filter FullyQualifiedName~ArmazenamentoArquivosTests
```

Expected: compile error, `ArmazenamentoArquivos` does not exist.

- [ ] **Step 3: Implement `ArmazenamentoArquivos.cs`**

`src/ApiKolossusSankhya/Services/ArmazenamentoArquivos.cs`:

```csharp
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

public sealed class ArmazenamentoArquivos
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
```

- [ ] **Step 4: Run tests — expect pass**

```bash
dotnet test tests/ApiKolossusSankhya.Tests --filter FullyQualifiedName~ArmazenamentoArquivosTests
```

Expected: all 10 tests pass.

- [ ] **Step 5: Commit**

```bash
git add src/ApiKolossusSankhya/Services/ArmazenamentoArquivos.cs tests/ApiKolossusSankhya.Tests/ArmazenamentoArquivosTests.cs
git commit -m "feat: add ArmazenamentoArquivos with streaming write and destination resolution"
```

---

## Task 5: BearerTokenMiddleware

**Files:**
- Create: `src/ApiKolossusSankhya/Auth/BearerTokenMiddleware.cs`

Note: this middleware is covered by the integration tests in Task 7 (unauthorized/forbidden cases hit the full pipeline, which exercises the middleware). No separate test file — avoiding redundancy.

- [ ] **Step 1: Implement `BearerTokenMiddleware.cs`**

`src/ApiKolossusSankhya/Auth/BearerTokenMiddleware.cs`:

```csharp
using System.Security.Cryptography;
using System.Text;
using ApiKolossusSankhya.Config;
using Microsoft.Extensions.Options;

namespace ApiKolossusSankhya.Auth;

public sealed class BearerTokenMiddleware
{
    private readonly RequestDelegate _next;
    private readonly byte[] _tokenEsperado;
    private readonly ILogger<BearerTokenMiddleware> _log;

    public BearerTokenMiddleware(
        RequestDelegate next,
        IOptions<ApiOptions> opts,
        ILogger<BearerTokenMiddleware> log)
    {
        _next = next;
        _log = log;
        _tokenEsperado = Encoding.UTF8.GetBytes(opts.Value.Token ?? "");
    }

    public async Task Invoke(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value ?? "";
        if (path.StartsWith("/health", StringComparison.OrdinalIgnoreCase))
        {
            await _next(ctx);
            return;
        }

        var header = ctx.Request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        if (!header.StartsWith(prefix, StringComparison.Ordinal))
        {
            await Negar(ctx, "Authorization ausente ou invalido", "TOKEN_INVALIDO", prefixoTokenParaLog: null);
            return;
        }

        var tokenRecebido = header.Substring(prefix.Length).Trim();
        var bytesRecebido = Encoding.UTF8.GetBytes(tokenRecebido);

        if (bytesRecebido.Length != _tokenEsperado.Length
            || !CryptographicOperations.FixedTimeEquals(bytesRecebido, _tokenEsperado))
        {
            await Negar(ctx, "Token invalido", "TOKEN_INVALIDO",
                prefixoTokenParaLog: tokenRecebido.Length >= 6 ? tokenRecebido.Substring(0, 6) : tokenRecebido);
            return;
        }

        await _next(ctx);
    }

    private async Task Negar(HttpContext ctx, string mensagem, string codigo, string? prefixoTokenParaLog)
    {
        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "desconhecido";
        _log.LogWarning("Auth falhou. IP={Ip} PrefixoToken={Prefixo}", ip, prefixoTokenParaLog ?? "(ausente)");
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        ctx.Response.ContentType = "application/json";
        await ctx.Response.WriteAsync($"{{\"erro\":\"{mensagem}\",\"codigo\":\"{codigo}\"}}");
    }
}

public static class BearerTokenMiddlewareExtensions
{
    public static IApplicationBuilder UseBearerToken(this IApplicationBuilder app)
        => app.UseMiddleware<BearerTokenMiddleware>();
}
```

- [ ] **Step 2: Verify build**

```bash
dotnet build
```

Expected: build succeeds.

- [ ] **Step 3: Commit**

```bash
git add src/ApiKolossusSankhya/Auth/BearerTokenMiddleware.cs
git commit -m "feat: add BearerTokenMiddleware with constant-time comparison"
```

---

## Task 6: Health endpoint + ApiFixture + health tests

**Files:**
- Create: `src/ApiKolossusSankhya/Endpoints/HealthEndpoint.cs`
- Create: `tests/ApiKolossusSankhya.Tests/TestFixtures/ApiFixture.cs`
- Test: `tests/ApiKolossusSankhya.Tests/HealthEndpointTests.cs`

- [ ] **Step 1: Write `HealthEndpoint.cs` (implementation first, because Program.cs needs it)**

`src/ApiKolossusSankhya/Endpoints/HealthEndpoint.cs`:

```csharp
using System.Reflection;
using ApiKolossusSankhya.Services;

namespace ApiKolossusSankhya.Endpoints;

public static class HealthEndpoint
{
    public static void MapHealth(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health", (ArmazenamentoArquivos armaz) =>
        {
            var destinos = armaz.VerificarSaudeDestinos();
            var algumFalhou = destinos.Values.Any(v => v != "ok");
            var versao = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0";

            return Results.Ok(new
            {
                status = algumFalhou ? "degraded" : "ok",
                versao,
                destinos
            });
        });
    }
}
```

- [ ] **Step 2: Write `ApiFixture.cs` (shared test fixture)**

`tests/ApiKolossusSankhya.Tests/TestFixtures/ApiFixture.cs`:

```csharp
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace ApiKolossusSankhya.Tests.TestFixtures;

public sealed class ApiFixture : WebApplicationFactory<Program>, IDisposable
{
    public string TempRoot { get; }
    public string PastaProd { get; }
    public string PastaHmlg { get; }
    public const string Token = "token-de-teste-xyz";

    private bool _hmlgQuebrado;

    public ApiFixture()
    {
        TempRoot = Path.Combine(Path.GetTempPath(), $"kolossus-tests-{Guid.NewGuid():N}");
        PastaProd = Path.Combine(TempRoot, "prod");
        PastaHmlg = Path.Combine(TempRoot, "hmlg");
        Directory.CreateDirectory(PastaProd);
        Directory.CreateDirectory(PastaHmlg);
    }

    public ApiFixture ComHmlgQuebrado()
    {
        _hmlgQuebrado = true;
        return this;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            var pastaHmlg = _hmlgQuebrado
                ? Path.Combine("/", "proc", "kolossus-hmlg-invalido-" + Guid.NewGuid().ToString("N"))
                : PastaHmlg;

            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Api:Token"] = Token,
                ["Api:Storage:DestinoPadrao"] = "PROD",
                ["Api:Storage:Destinos:PROD"] = PastaProd,
                ["Api:Storage:Destinos:HMLG"] = pastaHmlg,
                ["Api:Storage:MaxFileSizeMB"] = "1",
                ["Api:Storage:ExtensoesPermitidas:0"] = ".xml",
                ["Api:Storage:ExtensoesPermitidas:1"] = ".zip",
                ["Api:Logging:Path"] = Path.Combine(TempRoot, "logs")
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(TempRoot))
        {
            try { Directory.Delete(TempRoot, recursive: true); } catch { /* best effort */ }
        }
    }
}
```

Note: `MaxFileSizeMB = 1` so the 413 test in Task 7 can trigger without moving megabytes. The `_hmlgQuebrado` flag simulates a broken destination by pointing at a read-only path.

- [ ] **Step 3: Write `HealthEndpointTests.cs`**

`tests/ApiKolossusSankhya.Tests/HealthEndpointTests.cs`:

```csharp
using System.Net;
using System.Net.Http.Json;
using ApiKolossusSankhya.Tests.TestFixtures;
using Xunit;

namespace ApiKolossusSankhya.Tests;

public class HealthEndpointTests
{
    [Fact]
    public async Task Health_retorna_ok_sem_autorizacao()
    {
        using var fixture = new ApiFixture();
        using var client = fixture.CreateClient();

        var resp = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<HealthResponse>();
        Assert.NotNull(body);
        Assert.Equal("ok", body!.status);
        Assert.Equal("ok", body.destinos["PROD"]);
        Assert.Equal("ok", body.destinos["HMLG"]);
    }

    [Fact]
    public async Task Health_retorna_degraded_quando_destino_quebrado()
    {
        using var fixture = new ApiFixture().ComHmlgQuebrado();
        using var client = fixture.CreateClient();

        var resp = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<HealthResponse>();
        Assert.NotNull(body);
        Assert.Equal("degraded", body!.status);
        Assert.Equal("ok", body.destinos["PROD"]);
        Assert.StartsWith("erro:", body.destinos["HMLG"]);
    }

    private sealed record HealthResponse(string status, string versao, Dictionary<string, string> destinos);
}
```

- [ ] **Step 4: Wire endpoint and services in `Program.cs` (just enough for health to work)**

Overwrite `src/ApiKolossusSankhya/Program.cs`:

```csharp
using ApiKolossusSankhya.Auth;
using ApiKolossusSankhya.Config;
using ApiKolossusSankhya.Endpoints;
using ApiKolossusSankhya.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ApiOptions>(builder.Configuration.GetSection(ApiOptions.SectionName));
builder.Services.AddSingleton<NomeadorArquivo>();
builder.Services.AddSingleton<ArmazenamentoArquivos>();

var app = builder.Build();

app.UseBearerToken();
app.MapHealth();

app.Run();

public partial class Program { }
```

- [ ] **Step 5: Run tests**

```bash
dotnet test tests/ApiKolossusSankhya.Tests --filter FullyQualifiedName~HealthEndpointTests
```

Expected: 2 tests pass.

- [ ] **Step 6: Commit**

```bash
git add src/ApiKolossusSankhya/Endpoints/HealthEndpoint.cs src/ApiKolossusSankhya/Program.cs tests/ApiKolossusSankhya.Tests/TestFixtures/ApiFixture.cs tests/ApiKolossusSankhya.Tests/HealthEndpointTests.cs
git commit -m "feat: add /health endpoint with per-destination status"
```

---

## Task 7: Upload endpoint

**Files:**
- Create: `src/ApiKolossusSankhya/Endpoints/UploadEndpoint.cs`
- Modify: `src/ApiKolossusSankhya/Program.cs`
- Test: `tests/ApiKolossusSankhya.Tests/UploadEndpointTests.cs`

- [ ] **Step 1: Write failing tests**

`tests/ApiKolossusSankhya.Tests/UploadEndpointTests.cs`:

```csharp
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
    public async Task Upload_com_arquivo_acima_do_limite_retorna_413()
    {
        using var client = ClienteAutenticado();
        var grande = new byte[2 * 1024 * 1024]; // 2MB, limite no fixture e 1MB
        using var resp = await client.PostAsync("/api/arquivos", Form(grande, "grande.xml"));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, resp.StatusCode);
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
    public async Task Upload_feliz_zip_salva_arquivo()
    {
        using var client = ClienteAutenticado();
        var conteudo = new byte[] { 0x50, 0x4B, 0x03, 0x04 }; // header ZIP
        using var resp = await client.PostAsync("/api/arquivos", Form(conteudo, "pacote.zip", destino: "PROD"));

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<OkResponse>();
        Assert.EndsWith(".zip", body!.arquivo);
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
}
```

- [ ] **Step 2: Implement `UploadEndpoint.cs`**

`src/ApiKolossusSankhya/Endpoints/UploadEndpoint.cs`:

```csharp
using ApiKolossusSankhya.Config;
using ApiKolossusSankhya.Services;
using Microsoft.AspNetCore.Http.Features;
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

            var form = await req.ReadFormAsync(ct);

            var file = form.Files.GetFile("file");
            if (file is null || file.Length == 0)
            {
                return Results.BadRequest(new { erro = "Campo 'file' obrigatorio", codigo = "FILE_AUSENTE" });
            }

            var storage = opts.Value.Storage;
            if (file.Length > storage.MaxFileSizeBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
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
                    "Arquivo recebido. Destino={Destino} Arquivo={Arquivo} Tamanho={Tamanho} IdRecebimento={Id}",
                    resultado.DestinoChave, resultado.NomeFinal, resultado.TamanhoBytes, resultado.IdRecebimento);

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
```

- [ ] **Step 3: Update `Program.cs` to map upload + raise body size limit**

Overwrite `src/ApiKolossusSankhya/Program.cs`:

```csharp
using ApiKolossusSankhya.Auth;
using ApiKolossusSankhya.Config;
using ApiKolossusSankhya.Endpoints;
using ApiKolossusSankhya.Services;
using Microsoft.AspNetCore.Http.Features;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ApiOptions>(builder.Configuration.GetSection(ApiOptions.SectionName));
builder.Services.AddSingleton<NomeadorArquivo>();
builder.Services.AddSingleton<ArmazenamentoArquivos>();

var maxMb = builder.Configuration.GetValue<int>("Api:Storage:MaxFileSizeMB", 500);
var maxBytes = (long)maxMb * 1024L * 1024L;
// overhead de 1MB pro multipart envelope + outros campos
var maxBytesComFolga = maxBytes + 1024L * 1024L;

builder.WebHost.ConfigureKestrel(o =>
{
    o.Limits.MaxRequestBodySize = maxBytesComFolga;
});
builder.Services.Configure<FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = maxBytesComFolga;
    o.ValueLengthLimit = int.MaxValue;
});

var app = builder.Build();

app.UseBearerToken();
app.MapHealth();
app.MapUpload();

app.Run();

public partial class Program { }
```

- [ ] **Step 4: Run all tests**

```bash
dotnet test
```

Expected: all tests (NomeadorArquivo, ArmazenamentoArquivos, Health, Upload) pass. The 413 test relies on the fixture setting `MaxFileSizeMB=1` and uploading 2MB.

Important troubleshooting note: if `Upload_com_arquivo_acima_do_limite_retorna_413` fails with `500` or the connection resets, it means Kestrel's `MaxRequestBodySize` is being hit BEFORE the `ReadFormAsync` can evaluate `file.Length`. That is actually the correct protective behavior at the server level — but we want a clean `413`. The fixture sets `MaxFileSizeMB=1` → `maxBytesComFolga = 1MB + 1MB = 2MB`. The test uploads exactly 2MB which includes multipart overhead and pushes past the Kestrel limit, triggering a `413` automatically. If the response is `500` instead, reduce `maxBytesComFolga` in `Program.cs` to `maxBytes + 10 * 1024` (tighter overhead) so the size check runs on the app side.

- [ ] **Step 5: Commit**

```bash
git add src/ApiKolossusSankhya/Endpoints/UploadEndpoint.cs src/ApiKolossusSankhya/Program.cs tests/ApiKolossusSankhya.Tests/UploadEndpointTests.cs
git commit -m "feat: add POST /api/arquivos with validation and streaming write"
```

---

## Task 8: Serilog, Windows Service hosting, startup validation

**Files:**
- Modify: `src/ApiKolossusSankhya/Program.cs`

- [ ] **Step 1: Overwrite `Program.cs` with final production-ready version**

```csharp
using ApiKolossusSankhya.Auth;
using ApiKolossusSankhya.Config;
using ApiKolossusSankhya.Endpoints;
using ApiKolossusSankhya.Services;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using Serilog;
using Serilog.Events;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseWindowsService(o => o.ServiceName = "ApiKolossus");

var logPath = builder.Configuration.GetValue<string>("Api:Logging:Path") ?? "./logs";
Directory.CreateDirectory(logPath);

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File(
        formatter: new Serilog.Formatting.Json.JsonFormatter(renderMessage: true),
        path: Path.Combine(logPath, "api-.log"),
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 30,
        fileSizeLimitBytes: 50L * 1024L * 1024L,
        rollOnFileSizeLimit: true)
    .CreateLogger();

builder.Host.UseSerilog();

builder.Services.Configure<ApiOptions>(builder.Configuration.GetSection(ApiOptions.SectionName));
builder.Services.AddSingleton<NomeadorArquivo>();
builder.Services.AddSingleton<ArmazenamentoArquivos>();

var maxMb = builder.Configuration.GetValue<int>("Api:Storage:MaxFileSizeMB", 500);
var maxBytes = (long)maxMb * 1024L * 1024L;
var maxBytesComFolga = maxBytes + 1024L * 1024L;

builder.WebHost.ConfigureKestrel(o =>
{
    o.Limits.MaxRequestBodySize = maxBytesComFolga;
});
builder.Services.Configure<FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = maxBytesComFolga;
    o.ValueLengthLimit = int.MaxValue;
});

var app = builder.Build();

// Startup validation: token presente + pelo menos um destino gravavel
try
{
    var opts = app.Services.GetRequiredService<IOptions<ApiOptions>>().Value;
    if (string.IsNullOrWhiteSpace(opts.Token))
    {
        Log.Fatal("Api:Token nao configurado. Abortando startup.");
        Environment.Exit(2);
    }
    if (opts.Storage.Destinos.Count == 0)
    {
        Log.Fatal("Nenhum destino configurado em Api:Storage:Destinos. Abortando startup.");
        Environment.Exit(3);
    }
    var armaz = app.Services.GetRequiredService<ArmazenamentoArquivos>();
    var saude = armaz.VerificarSaudeDestinos();
    var ok = saude.Where(kv => kv.Value == "ok").Select(kv => kv.Key).ToList();
    var falhos = saude.Where(kv => kv.Value != "ok").ToList();
    foreach (var f in falhos) Log.Warning("Destino {Chave} falhou health check: {Motivo}", f.Key, f.Value);
    if (ok.Count == 0)
    {
        Log.Fatal("Nenhum destino passou no health check. Abortando startup.");
        Environment.Exit(4);
    }
    Log.Information("Startup OK. Destinos validos: {Destinos}. Porta Kestrel herdada de ASPNETCORE_URLS.", string.Join(",", ok));
}
catch (Exception ex)
{
    Log.Fatal(ex, "Falha na validacao de startup.");
    Environment.Exit(5);
}

app.UseSerilogRequestLogging();
app.UseBearerToken();
app.MapHealth();
app.MapUpload();

app.Run();

public partial class Program { }
```

- [ ] **Step 2: Run all tests (startup validation runs in test host too)**

```bash
dotnet test
```

Expected: all tests pass. The test fixture sets a valid token and a valid `PROD` destination, so startup validation passes.

- [ ] **Step 3: Smoke test the binary manually**

```bash
dotnet run --project src/ApiKolossusSankhya &
sleep 2
curl -s http://localhost:5000/health | head -200
curl -s -o /dev/null -w "%{http_code}\n" http://localhost:5000/api/arquivos -X POST
kill %1
```

Expected: `/health` returns JSON `{"status":"ok",...}`; POST without auth returns `401`.

- [ ] **Step 4: Commit**

```bash
git add src/ApiKolossusSankhya/Program.cs
git commit -m "feat: wire Serilog, Windows Service hosting, and startup validation"
```

---

## Task 9: appsettings templates

**Files:**
- Modify: `src/ApiKolossusSankhya/appsettings.json`
- Create: `src/ApiKolossusSankhya/appsettings.Production.json.sample`

- [ ] **Step 1: Overwrite `appsettings.json` with template values**

```json
{
  "Api": {
    "Token": "",
    "Storage": {
      "Destinos": {
        "PROD": "./storage/prod",
        "HMLG": "./storage/hmlg"
      },
      "DestinoPadrao": "PROD",
      "MaxFileSizeMB": 500,
      "ExtensoesPermitidas": [".xml", ".zip"]
    },
    "Logging": {
      "Path": "./logs"
    }
  },
  "Kestrel": {
    "Endpoints": {
      "Http": {
        "Url": "http://0.0.0.0:8080"
      }
    }
  }
}
```

Note: `Token` is intentionally empty so the committed default cannot be deployed by accident — startup validation aborts if empty.

- [ ] **Step 2: Create `appsettings.Production.json.sample`**

```json
{
  "Api": {
    "Token": "TROQUE-POR-UM-TOKEN-FORTE-DE-32-CARACTERES",
    "Storage": {
      "Destinos": {
        "PROD": "/var/lib/kolossus/prod",
        "HMLG": "/var/lib/kolossus/hmlg"
      },
      "DestinoPadrao": "PROD",
      "MaxFileSizeMB": 500
    }
  }
}
```

Note: on Windows replace paths with e.g. `"D:\\Kolossus\\prod"`. The `.sample` suffix means `.gitignore` (which ignores `appsettings.*.json`) does NOT hide this file — it's a committed template.

- [ ] **Step 3: Verify build and tests still pass**

```bash
dotnet build && dotnet test
```

Expected: all green.

- [ ] **Step 4: Commit**

```bash
git add src/ApiKolossusSankhya/appsettings.json src/ApiKolossusSankhya/appsettings.Production.json.sample
git commit -m "chore: add appsettings templates with safe empty defaults"
```

---

## Task 10: Deploy artifacts (systemd + Windows install script)

**Files:**
- Create: `deploy/linux/api-kolossus.service`
- Create: `deploy/windows/install-service.cmd`
- Create: `deploy/windows/uninstall-service.cmd`

- [ ] **Step 1: Create `deploy/linux/api-kolossus.service`**

```ini
[Unit]
Description=API Kolossus Sankhya
After=network.target

[Service]
Type=notify
WorkingDirectory=/opt/api-kolossus
ExecStart=/opt/api-kolossus/ApiKolossusSankhya
Restart=on-failure
RestartSec=5
User=kolossus
Group=kolossus
Environment=ASPNETCORE_ENVIRONMENT=Production
Environment=ASPNETCORE_URLS=http://0.0.0.0:8080
# Preencha as variaveis abaixo com os valores reais antes de habilitar o service:
# Environment=Api__Token=xxxxxxxxxxxxxxxxxxxx
# Environment=Api__Storage__Destinos__PROD=/var/lib/kolossus/prod
# Environment=Api__Storage__Destinos__HMLG=/var/lib/kolossus/hmlg

[Install]
WantedBy=multi-user.target
```

- [ ] **Step 2: Create `deploy/windows/install-service.cmd`**

```cmd
@echo off
REM Instala a API como Windows Service.
REM Executar como Administrador, a partir da pasta onde esta o ApiKolossusSankhya.exe

set SERVICE_NAME=ApiKolossus
set EXE_PATH=%~dp0ApiKolossusSankhya.exe

if not exist "%EXE_PATH%" (
    echo ERRO: %EXE_PATH% nao encontrado.
    exit /b 1
)

sc create %SERVICE_NAME% binPath= "%EXE_PATH%" start= auto DisplayName= "API Kolossus Sankhya"
sc description %SERVICE_NAME% "Recebimento de arquivos do addon Kolossus Sankhya"
sc failure %SERVICE_NAME% reset= 86400 actions= restart/5000/restart/5000/restart/5000

echo.
echo Servico instalado. Configure o token e os destinos em appsettings.Production.json
echo ou via setx /M, depois inicie:
echo   sc start %SERVICE_NAME%
```

- [ ] **Step 3: Create `deploy/windows/uninstall-service.cmd`**

```cmd
@echo off
set SERVICE_NAME=ApiKolossus
sc stop %SERVICE_NAME%
sc delete %SERVICE_NAME%
echo Servico %SERVICE_NAME% removido.
```

- [ ] **Step 4: Commit**

```bash
git add deploy/
git commit -m "chore: add systemd unit and Windows service install scripts"
```

---

## Task 11: README

**Files:**
- Create: `README.md`

- [ ] **Step 1: Write `README.md`**

```markdown
# API Kolossus Sankhya

API HTTP multiplataforma (.NET 8) que recebe arquivos XML ou ZIP enviados
pelo addon Kolossus do Sankhya e os armazena em disco.

Design: `docs/superpowers/specs/2026-04-24-api-kolossus-sankhya-design.md`.

## Build

Requer .NET SDK 8.

```bash
# Linux self-contained
dotnet publish src/ApiKolossusSankhya -c Release -r linux-x64 --self-contained -o dist/linux

# Windows self-contained (cross-compile do Linux funciona)
dotnet publish src/ApiKolossusSankhya -c Release -r win-x64 --self-contained -o dist/windows
```

Saida: binario unico (`ApiKolossusSankhya` ou `.exe`) + `appsettings.json`.

## Configuracao

Ver `src/ApiKolossusSankhya/appsettings.Production.json.sample` como referencia.

Precedencia: env vars > `appsettings.<Environment>.json` > `appsettings.json`.

Campos minimos obrigatorios (startup aborta se faltarem):
- `Api:Token` — token Bearer que o ERP envia em `Authorization: Bearer <token>`.
- `Api:Storage:Destinos` — mapa chave -> caminho absoluto (pelo menos um).

Opcional:
- `Api:Storage:DestinoPadrao` — chave usada quando o ERP nao manda `destino`.
- `Api:Storage:MaxFileSizeMB` — default 500.
- `Api:Storage:ExtensoesPermitidas` — default `[".xml", ".zip"]`.
- `Api:Logging:Path` — pasta de logs rotativos, default `./logs`.

Env vars (usando `__` como separador):

```bash
# Linux
export Api__Token=xxx
export Api__Storage__Destinos__PROD=/var/lib/kolossus/prod

# Windows
setx /M Api__Token "xxx"
setx /M Api__Storage__Destinos__PROD "D:\Kolossus\prod"
```

## Deploy

### Linux (systemd)

```bash
sudo useradd -r -s /usr/sbin/nologin kolossus
sudo mkdir -p /opt/api-kolossus /var/lib/kolossus/prod
sudo chown -R kolossus:kolossus /var/lib/kolossus
sudo cp dist/linux/* /opt/api-kolossus/
sudo cp deploy/linux/api-kolossus.service /etc/systemd/system/
# editar /etc/systemd/system/api-kolossus.service e preencher env vars
sudo systemctl daemon-reload
sudo systemctl enable --now api-kolossus
sudo journalctl -u api-kolossus -f
```

### Windows

1. Copie `dist\windows\*` para a pasta de instalacao (ex: `D:\api-kolossus\`).
2. Crie `appsettings.Production.json` na mesma pasta a partir de
   `appsettings.Production.json.sample`.
3. Execute `deploy\windows\install-service.cmd` como Administrador.
4. Inicie com `sc start ApiKolossus` (ou pelo services.msc).

## Contrato HTTP

### `POST /api/arquivos`

- Headers: `Authorization: Bearer <token>`, `Content-Type: multipart/form-data`.
- Header opcional: `X-Destino: PROD` (ou outra chave configurada).
- Body multipart:
  - `file` (binary, obrigatorio) — XML ou ZIP.
  - `destino` (text, opcional) — prevalece sobre `X-Destino`.
  - `metadata` (text/json, opcional) — aceito e ignorado.

Respostas:

- `200` — `{ "recebido": true, "arquivo": "...", "destino": "...", "tamanho_bytes": N, "id_recebimento": "..." }`
- `401` — token invalido.
- `400` — `FILE_AUSENTE` ou `DESTINO_INVALIDO`.
- `413` — arquivo maior que `MaxFileSizeMB`.
- `415` — extensao nao permitida.
- `500` — `ERRO_IO` (falha ao gravar em disco).

### `GET /health`

Sem autorizacao. Retorna status e saude de cada destino.

## Testes

```bash
dotnet test
```

## Reverse proxy recomendado

Em producao, coloque Nginx ou IIS na frente do Kestrel para TLS e rate limiting.
No Nginx, lembre-se de ajustar `client_max_body_size` para combinar com
`MaxFileSizeMB`.
```

- [ ] **Step 2: Commit**

```bash
git add README.md
git commit -m "docs: add README with build, config, deploy, and HTTP contract"
```

---

## Task 12: Final verification

- [ ] **Step 1: Full clean build + test**

```bash
dotnet clean && dotnet build && dotnet test
```

Expected: 0 errors, 0 warnings, all tests pass.

- [ ] **Step 2: Verify publish for both platforms**

```bash
dotnet publish src/ApiKolossusSankhya -c Release -r linux-x64 --self-contained -o dist/linux
dotnet publish src/ApiKolossusSankhya -c Release -r win-x64 --self-contained -o dist/windows
ls -la dist/linux/ApiKolossusSankhya dist/windows/ApiKolossusSankhya.exe
```

Expected: both binaries exist, `ApiKolossusSankhya` is executable on Linux.

- [ ] **Step 3: Smoke test the Linux binary**

```bash
cd dist/linux
cat > appsettings.Production.json <<'EOF'
{
  "Api": {
    "Token": "smoke-test-token",
    "Storage": { "Destinos": { "PROD": "./smoke-storage" }, "DestinoPadrao": "PROD" }
  }
}
EOF
ASPNETCORE_ENVIRONMENT=Production ASPNETCORE_URLS=http://localhost:18080 ./ApiKolossusSankhya &
sleep 3

# Health
curl -s http://localhost:18080/health

# Upload feliz
echo "<cte>oi</cte>" > /tmp/cte-smoke.xml
curl -s -H "Authorization: Bearer smoke-test-token" \
     -F "file=@/tmp/cte-smoke.xml" \
     http://localhost:18080/api/arquivos

# Upload sem auth deve falhar
curl -s -o /dev/null -w "%{http_code}\n" \
     -F "file=@/tmp/cte-smoke.xml" \
     http://localhost:18080/api/arquivos

kill %1
ls smoke-storage/
cd ../..
```

Expected:
- `/health` retorna `{"status":"ok",...}`.
- Upload com auth retorna JSON com `"recebido": true`.
- Upload sem auth retorna `401`.
- `smoke-storage/` contem um arquivo `.xml` com o timestamp do teste.

- [ ] **Step 4: Final commit if any fix was needed**

Only commit if there was a fix. Otherwise the plan is complete.

---

## Self-Review

**Spec coverage:**
- Sec 3 (estrutura) → File Map matches exactly.
- Sec 4 (config) → Task 2 (models) + Task 9 (templates) + Task 8 (startup validation).
- Sec 5.1-5.4 (HTTP contract) → Task 7 (upload) covers every header, field, validation, response.
- Sec 5.5 (health) → Task 6.
- Sec 6 (security) → Task 5 (Bearer middleware with FixedTimeEquals), filename sanitized via NomeadorArquivo (Task 3, never uses original name).
- Sec 7 (logging) → Task 8 (Serilog wiring with rolling file).
- Sec 8 (tests) → Tasks 3, 4, 6, 7 cover all listed scenarios.
- Sec 9 (deploy) → Task 10 (systemd + Windows) + Task 11 (README instructions) + Task 12 (verify publish).
- Sec 11 (riscos) → documented, no action needed in v1.

No gaps.

**Placeholder scan:** No TBDs, every code step has full code, every command has expected output.

**Type consistency:**
- `ResolverDestino(campoMultipart, headerXDestino)` — signature identical between Task 4 test and Task 4 impl.
- `GravarAsync(chaveDestino, conteudo, filenameOriginal, ct)` — same everywhere.
- `VerificarSaudeDestinos()` — same in Task 4 impl, Task 6 endpoint, Task 8 startup.
- `ApiFixture.Token` constant shared across Upload and Health tests.
- Response shape `(bool recebido, string arquivo, string destino, long tamanho_bytes, string id_recebimento)` matches spec sec 5.4 and endpoint impl in Task 7.

Consistent.
