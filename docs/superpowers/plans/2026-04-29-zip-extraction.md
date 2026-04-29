# ZIP Extraction Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** When the upload endpoint receives a `.zip`, stage it in an intermediate folder, validate against zip-bomb/zip-slip, extract `.xml` entries (silently ignoring others), atomically copy to the destination preserving original names with collision suffix, rollback on partial failure, and respond with a list of stored files.

**Architecture:** New `ProcessadorZip` service orchestrates the zip flow. `ArmazenamentoArquivos` gains two helpers (`ResolverPastaDestino`, `CopiarPreservandoNomeAsync`) used by the new service. Endpoint branches on extension. Staging folder is configurable, validated at startup, and isolated from destinations.

**Tech Stack:** .NET 8, ASP.NET Core Minimal API, `System.IO.Compression.ZipFile` / `ZipArchive`, xUnit + `WebApplicationFactory`, Serilog.

---

## File Map

**Created:**
- `src/ApiKolossusSankhya/Config/ZipOptions.cs`
- `src/ApiKolossusSankhya/Services/ProcessadorZip.cs` (with inline exception types)
- `tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs`
- `tests/ApiKolossusSankhya.Tests/TestFixtures/ZipBuilder.cs` (helper to build zips in memory for tests)

**Modified:**
- `src/ApiKolossusSankhya/Config/StorageOptions.cs` — add `PastaIntermediaria` and `Zip`
- `src/ApiKolossusSankhya/Services/ArmazenamentoArquivos.cs` — add `ResolverPastaDestino`, `CopiarPreservandoNomeAsync`
- `src/ApiKolossusSankhya/Endpoints/UploadEndpoint.cs` — branch on `.zip`, map zip exceptions to HTTP codes
- `src/ApiKolossusSankhya/Program.cs` — register `ProcessadorZip`, validate staging at startup
- `src/ApiKolossusSankhya/appsettings.json` — add `PastaIntermediaria` and `Zip` block
- `tests/ApiKolossusSankhya.Tests/TestFixtures/ApiFixture.cs` — configure staging path
- `tests/ApiKolossusSankhya.Tests/ArmazenamentoArquivosTests.cs` — tests for new helpers
- `tests/ApiKolossusSankhya.Tests/UploadEndpointTests.cs` — replace existing zip happy path test, add zip integration tests
- `README.md` — document new behavior, new config, new error codes

---

## Task 1: Add `ZipOptions` and extend `StorageOptions`

**Files:**
- Create: `src/ApiKolossusSankhya/Config/ZipOptions.cs`
- Modify: `src/ApiKolossusSankhya/Config/StorageOptions.cs`

- [ ] **Step 1: Create `ZipOptions.cs`**

```csharp
namespace ApiKolossusSankhya.Config;

public sealed class ZipOptions
{
    public int MaxArquivos { get; set; } = 1000;
    public long MaxBytesDescompactados { get; set; } = 2L * 1024L * 1024L * 1024L; // 2 GiB
}
```

- [ ] **Step 2: Extend `StorageOptions.cs`**

Replace the existing file with:

```csharp
namespace ApiKolossusSankhya.Config;

public sealed class StorageOptions
{
    public Dictionary<string, string> Destinos { get; set; } = new();
    public string DestinoPadrao { get; set; } = "";
    public int MaxFileSizeMB { get; set; } = 500;
    public string[] ExtensoesPermitidas { get; set; } = new[] { ".xml", ".zip" };
    public string PastaIntermediaria { get; set; } = "";
    public ZipOptions Zip { get; set; } = new();

    public long MaxFileSizeBytes => (long)MaxFileSizeMB * 1024L * 1024L;
}
```

- [ ] **Step 3: Build to verify it compiles**

Run: `dotnet build src/ApiKolossusSankhya/ApiKolossusSankhya.csproj -c Debug --nologo`
Expected: `Compilação com êxito` with 0 errors.

- [ ] **Step 4: Run existing tests (regression check)**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --nologo`
Expected: all existing tests pass (no behavior changed yet).

- [ ] **Step 5: Commit**

```bash
git add src/ApiKolossusSankhya/Config/ZipOptions.cs src/ApiKolossusSankhya/Config/StorageOptions.cs
git commit -m "feat: add ZipOptions and PastaIntermediaria to StorageOptions"
```

---

## Task 2: `ArmazenamentoArquivos.ResolverPastaDestino`

**Files:**
- Modify: `src/ApiKolossusSankhya/Services/ArmazenamentoArquivos.cs`
- Test: `tests/ApiKolossusSankhya.Tests/ArmazenamentoArquivosTests.cs`

- [ ] **Step 1: Write the failing test**

Append to `ArmazenamentoArquivosTests.cs` (inside the class, before the closing brace):

```csharp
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
```

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~ResolverPastaDestino" --nologo`
Expected: FAIL — `'ArmazenamentoArquivos' does not contain a definition for 'ResolverPastaDestino'`.

- [ ] **Step 3: Implement the method**

In `src/ApiKolossusSankhya/Services/ArmazenamentoArquivos.cs`, add this method after `DestinoExiste` (line ~37):

```csharp
public string ResolverPastaDestino(string chave)
{
    if (!_storage.Destinos.TryGetValue(chave, out var pasta))
        throw new KeyNotFoundException($"Destino '{chave}' nao configurado");
    return pasta;
}
```

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~ResolverPastaDestino" --nologo`
Expected: 2 tests passing.

- [ ] **Step 5: Commit**

```bash
git add src/ApiKolossusSankhya/Services/ArmazenamentoArquivos.cs tests/ApiKolossusSankhya.Tests/ArmazenamentoArquivosTests.cs
git commit -m "feat: ArmazenamentoArquivos.ResolverPastaDestino"
```

---

## Task 3: `ArmazenamentoArquivos.CopiarPreservandoNomeAsync` — happy path

**Files:**
- Modify: `src/ApiKolossusSankhya/Services/ArmazenamentoArquivos.cs`
- Test: `tests/ApiKolossusSankhya.Tests/ArmazenamentoArquivosTests.cs`

- [ ] **Step 1: Write the failing test**

Append to `ArmazenamentoArquivosTests.cs`:

```csharp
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
```

- [ ] **Step 2: Run test to verify failure**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~CopiarPreservandoNomeAsync_sem_colisao" --nologo`
Expected: FAIL — method not defined; also `ArquivoGravado` type not defined yet.

- [ ] **Step 3: Add `ArquivoGravado` record and method**

In `src/ApiKolossusSankhya/Services/ArmazenamentoArquivos.cs`, after the existing `ResultadoGravacao` record (line ~12) add:

```csharp
public sealed record ArquivoGravado(string NomeFinal, long TamanhoBytes);
```

Then add this method to the `ArmazenamentoArquivos` class (after `ResolverPastaDestino`):

```csharp
public async Task<ArquivoGravado> CopiarPreservandoNomeAsync(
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
        try
        {
            await using var dest = new FileStream(
                caminhoFinal, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 81920, useAsync: true);
            await using var src = new FileStream(
                caminhoOrigem, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 81920, useAsync: true);
            await src.CopyToAsync(dest, 81920, ct);
            return new ArquivoGravado(candidato, dest.Length);
        }
        catch (IOException) when (File.Exists(caminhoFinal))
        {
            candidato = $"{baseSemExt}_{tentativa + 1}{ext}";
        }
    }

    throw new IOException($"Nao foi possivel resolver colisao de nome para '{nomeDesejado}' apos 1000 tentativas");
}
```

- [ ] **Step 4: Run test to verify pass**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~CopiarPreservandoNomeAsync_sem_colisao" --nologo`
Expected: 1 test passing.

- [ ] **Step 5: Commit**

```bash
git add src/ApiKolossusSankhya/Services/ArmazenamentoArquivos.cs tests/ApiKolossusSankhya.Tests/ArmazenamentoArquivosTests.cs
git commit -m "feat: CopiarPreservandoNomeAsync happy path"
```

---

## Task 4: `CopiarPreservandoNomeAsync` — collision suffix

**Files:**
- Test: `tests/ApiKolossusSankhya.Tests/ArmazenamentoArquivosTests.cs`

(implementation already done in Task 3; this task verifies collision behavior with tests)

- [ ] **Step 1: Write the failing tests**

Append to `ArmazenamentoArquivosTests.cs`:

```csharp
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
```

- [ ] **Step 2: Run tests**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~CopiarPreservandoNomeAsync" --nologo`
Expected: all 4 tests passing.

- [ ] **Step 3: Commit**

```bash
git add tests/ApiKolossusSankhya.Tests/ArmazenamentoArquivosTests.cs
git commit -m "test: collision suffix on CopiarPreservandoNomeAsync"
```

---

## Task 5: Test fixture — `ZipBuilder` helper

**Files:**
- Create: `tests/ApiKolossusSankhya.Tests/TestFixtures/ZipBuilder.cs`

- [ ] **Step 1: Create the helper**

```csharp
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
```

- [ ] **Step 2: Build to verify**

Run: `dotnet build tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --nologo`
Expected: build succeeds.

- [ ] **Step 3: Commit**

```bash
git add tests/ApiKolossusSankhya.Tests/TestFixtures/ZipBuilder.cs
git commit -m "test: add ZipBuilder helper"
```

---

## Task 6: `ProcessadorZip` skeleton with happy path (single XML)

**Files:**
- Create: `src/ApiKolossusSankhya/Services/ProcessadorZip.cs`
- Create: `tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs`

- [ ] **Step 1: Write the failing test**

Create `tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs`:

```csharp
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

        var resultado = await svc.ProcessarAsync(stream, "PROD", id);

        Assert.Equal(id, resultado.IdRecebimento);
        Assert.Equal("PROD", resultado.DestinoChave);
        Assert.Single(resultado.Arquivos);
        Assert.Equal("nfe_1.xml", resultado.Arquivos[0].NomeFinal);
        Assert.Equal(conteudoXml.Length, resultado.Arquivos[0].TamanhoBytes);

        var caminhoFinal = Path.Combine(_destino, "nfe_1.xml");
        Assert.True(File.Exists(caminhoFinal));
        Assert.Equal(conteudoXml, await File.ReadAllBytesAsync(caminhoFinal));
    }
}
```

- [ ] **Step 2: Run test to verify failure**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~ProcessadorZip" --nologo`
Expected: FAIL — `ProcessadorZip` does not exist.

- [ ] **Step 3: Create `ProcessadorZip.cs` with happy path implementation**

```csharp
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
        var pastaStaging = Path.Combine(_storage.PastaIntermediaria, idRecebimento);
        var pastaExtraido = Path.Combine(pastaStaging, "extraido");
        Directory.CreateDirectory(pastaExtraido);

        var caminhoZip = Path.Combine(pastaStaging, "original.zip");
        await using (var dest = new FileStream(
            caminhoZip, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 81920, useAsync: true))
        {
            await zipStream.CopyToAsync(dest, 81920, ct);
        }

        ZipArchive archive;
        try
        {
            archive = ZipFile.OpenRead(caminhoZip);
        }
        catch (InvalidDataException ex)
        {
            throw new ZipInvalidoException("Arquivo zip invalido ou corrompido", ex);
        }

        using (archive)
        {
            var stagingNorm = Path.GetFullPath(pastaStaging);
            var prefixoSeguro = stagingNorm.EndsWith(Path.DirectorySeparatorChar)
                ? stagingNorm
                : stagingNorm + Path.DirectorySeparatorChar;

            // Filtra entries (ignora diretorios)
            var entriesArquivo = archive.Entries
                .Where(e => !string.IsNullOrEmpty(Path.GetFileName(e.FullName)))
                .ToList();

            // Validacao zip-slip pra todos
            foreach (var entry in entriesArquivo)
            {
                var alvo = Path.GetFullPath(Path.Combine(pastaStaging, entry.FullName));
                if (!alvo.StartsWith(prefixoSeguro, StringComparison.Ordinal))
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

            // Extrai cada XML pra staging com nome interno unico
            var paraExtrair = new List<(string nomeOriginal, string caminhoStaging)>();
            foreach (var entry in entriesXml)
            {
                var nomeOriginal = Path.GetFileName(entry.FullName);
                var caminhoSt = Path.Combine(pastaExtraido, $"{Guid.NewGuid():N}.xml");
                entry.ExtractToFile(caminhoSt, overwrite: false);
                paraExtrair.Add((nomeOriginal, caminhoSt));
            }

            // Copia atomica pro destino com rollback em caso de falha
            var copiados = new List<string>();
            try
            {
                var arquivos = new List<ArquivoGravado>(paraExtrair.Count);
                foreach (var (nomeOriginal, caminhoSt) in paraExtrair)
                {
                    var copiado = await _armaz.CopiarPreservandoNomeAsync(pastaDestino, caminhoSt, nomeOriginal, ct);
                    copiados.Add(Path.Combine(pastaDestino, copiado.NomeFinal));
                    arquivos.Add(copiado);
                }

                Directory.Delete(pastaStaging, recursive: true);
                return new ResultadoLote(idRecebimento, chaveDestino, arquivos);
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
    }
}
```

- [ ] **Step 4: Run test to verify pass**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~ProcessadorZip" --nologo`
Expected: 1 test passing.

- [ ] **Step 5: Commit**

```bash
git add src/ApiKolossusSankhya/Services/ProcessadorZip.cs tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs
git commit -m "feat: ProcessadorZip with happy path single XML"
```

---

## Task 7: `ProcessadorZip` — multiple XMLs and flatten subfolders

**Files:**
- Test: `tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs`

(impl from Task 6 already handles flatten via `Path.GetFileName(entry.FullName)`)

- [ ] **Step 1: Write the failing tests**

Append inside `ProcessadorZipTests` class:

```csharp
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
    // Nao deve ter subpastas no destino
    Assert.False(Directory.Exists(Path.Combine(_destino, "pasta1")));
    Assert.False(Directory.Exists(Path.Combine(_destino, "pasta2")));
}
```

- [ ] **Step 2: Run tests**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~ProcessadorZip" --nologo`
Expected: 3 tests passing (1 from Task 6 + 2 new).

- [ ] **Step 3: Commit**

```bash
git add tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs
git commit -m "test: ProcessadorZip multiple XMLs and flatten"
```

---

## Task 8: `ProcessadorZip` — filter non-XML and empty zip

**Files:**
- Test: `tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs`

(impl already handles both)

- [ ] **Step 1: Write the failing tests**

Append:

```csharp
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
public async Task ProcessarAsync_zip_com_so_diretorio_lanca_ZipVazioException()
{
    var (svc, _) = Criar();
    // Entry de diretorio (nome termina em /)
    var bytes = ZipBuilder.Build(("pasta/", Array.Empty<byte>()));
    using var stream = new MemoryStream(bytes);

    await Assert.ThrowsAsync<ZipVazioException>(
        () => svc.ProcessarAsync(stream, "PROD", Guid.NewGuid().ToString("D")));
}
```

- [ ] **Step 2: Run tests**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~ProcessadorZip" --nologo`
Expected: all ProcessadorZip tests passing.

- [ ] **Step 3: Commit**

```bash
git add tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs
git commit -m "test: ProcessadorZip filter non-XML and empty zip"
```

---

## Task 9: `ProcessadorZip` — collision in destination

**Files:**
- Test: `tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs`

- [ ] **Step 1: Write the failing test**

Append:

```csharp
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
    var nomes = r.Arquivos.Select(a => a.NomeFinal).OrderBy(n => n).ToList();
    Assert.Equal(new[] { "nfe.xml", "nfe_2.xml" }, nomes);
    Assert.True(File.Exists(Path.Combine(_destino, "nfe.xml")));
    Assert.True(File.Exists(Path.Combine(_destino, "nfe_2.xml")));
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
```

- [ ] **Step 2: Run tests**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~ProcessadorZip" --nologo`
Expected: all passing.

- [ ] **Step 3: Commit**

```bash
git add tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs
git commit -m "test: ProcessadorZip collision in destination"
```

---

## Task 10: `ProcessadorZip` — limit `MaxArquivos`

**Files:**
- Test: `tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs`
- Modify: `src/ApiKolossusSankhya/Services/ProcessadorZip.cs`

- [ ] **Step 1: Write the failing test**

Append:

```csharp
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
```

- [ ] **Step 2: Run test to verify failure**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~excede_MaxArquivos" --nologo`
Expected: FAIL — currently no validation, copies all 3.

- [ ] **Step 3: Add validation in `ProcessadorZip.cs`**

In `ProcessarAsync`, after building `entriesArquivo` (the list filtering out directories) and BEFORE the zip-slip check, add:

```csharp
            if (entriesArquivo.Count > _storage.Zip.MaxArquivos)
                throw new ZipMuitosArquivosException(
                    $"Zip contem {entriesArquivo.Count} arquivos, limite e {_storage.Zip.MaxArquivos}");
```

- [ ] **Step 4: Run test to verify pass**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~ProcessadorZip" --nologo`
Expected: all passing.

- [ ] **Step 5: Commit**

```bash
git add src/ApiKolossusSankhya/Services/ProcessadorZip.cs tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs
git commit -m "feat: ProcessadorZip MaxArquivos limit"
```

---

## Task 11: `ProcessadorZip` — limit `MaxBytesDescompactados`

**Files:**
- Test: `tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs`
- Modify: `src/ApiKolossusSankhya/Services/ProcessadorZip.cs`

- [ ] **Step 1: Write the failing test**

Append:

```csharp
[Fact]
public async Task ProcessarAsync_excede_MaxBytesDescompactados_lanca_ZipMuitoGrandeException()
{
    // limite 1KB; zip com 2 arquivos de 1KB cada = 2KB descompactado
    var (svc, _) = Criar(maxBytes: 1024);
    var bytes = ZipBuilder.BuildBomb(qtdArquivos: 2, bytesPorArquivo: 1024);
    using var stream = new MemoryStream(bytes);

    await Assert.ThrowsAsync<ZipMuitoGrandeException>(
        () => svc.ProcessarAsync(stream, "PROD", Guid.NewGuid().ToString("D")));

    Assert.Empty(Directory.GetFiles(_destino));
}
```

- [ ] **Step 2: Run test to verify failure**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~excede_MaxBytes" --nologo`
Expected: FAIL.

- [ ] **Step 3: Add validation in `ProcessadorZip.cs`**

Right after the `MaxArquivos` check from Task 10, add:

```csharp
            var totalDescompactado = entriesArquivo.Sum(e => e.Length);
            if (totalDescompactado > _storage.Zip.MaxBytesDescompactados)
                throw new ZipMuitoGrandeException(
                    $"Zip descompactado teria {totalDescompactado} bytes, limite e {_storage.Zip.MaxBytesDescompactados}");
```

- [ ] **Step 4: Run tests**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~ProcessadorZip" --nologo`
Expected: all passing.

- [ ] **Step 5: Commit**

```bash
git add src/ApiKolossusSankhya/Services/ProcessadorZip.cs tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs
git commit -m "feat: ProcessadorZip MaxBytesDescompactados limit"
```

---

## Task 12: `ProcessadorZip` — zip-slip protection

**Files:**
- Test: `tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs`

(impl already in Task 6)

- [ ] **Step 1: Write the failing test**

Append:

```csharp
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
```

- [ ] **Step 2: Run test**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~path_traversal" --nologo`
Expected: PASS (Task 6 already implemented this check).

- [ ] **Step 3: Commit**

```bash
git add tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs
git commit -m "test: ProcessadorZip zip-slip protection"
```

---

## Task 13: `ProcessadorZip` — corrupt zip

**Files:**
- Test: `tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs`

- [ ] **Step 1: Write the failing test**

Append:

```csharp
[Fact]
public async Task ProcessarAsync_zip_corrompido_lanca_ZipInvalidoException()
{
    var (svc, _) = Criar();
    // Bytes que nao sao zip valido
    var bytes = new byte[] { 0x50, 0x4B, 0x03, 0x04, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
    using var stream = new MemoryStream(bytes);

    await Assert.ThrowsAsync<ZipInvalidoException>(
        () => svc.ProcessarAsync(stream, "PROD", Guid.NewGuid().ToString("D")));
}
```

- [ ] **Step 2: Run tests**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~corrompido" --nologo`
Expected: PASS.

- [ ] **Step 3: Commit**

```bash
git add tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs
git commit -m "test: ProcessadorZip corrupt zip"
```

---

## Task 14: `ProcessadorZip` — staging is preserved on failure, deleted on success

**Files:**
- Test: `tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs`

- [ ] **Step 1: Write the failing tests**

Append:

```csharp
[Fact]
public async Task ProcessarAsync_sucesso_apaga_staging()
{
    var (svc, _) = Criar();
    var id = Guid.NewGuid().ToString("D");
    var bytes = ZipBuilder.Build(("a.xml", new byte[] { 1 }));
    using var stream = new MemoryStream(bytes);

    await svc.ProcessarAsync(stream, "PROD", id);

    var pastaStaging = Path.Combine(_staging, id);
    Assert.False(Directory.Exists(pastaStaging));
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
```

- [ ] **Step 2: Run tests**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~staging" --nologo`
Expected: PASS (impl from Task 6 already does it correctly).

- [ ] **Step 3: Commit**

```bash
git add tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs
git commit -m "test: ProcessadorZip staging lifecycle"
```

---

## Task 15: `ProcessadorZip` — rollback on partial copy failure

**Files:**
- Test: `tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs`

- [ ] **Step 1: Write the failing test**

The strategy: pre-create a *directory* at the destination with the name of the second XML — this makes `FileMode.CreateNew` fail with `IOException` when the second file is being copied (and it's an `IOException` that is NOT recoverable as a collision because `File.Exists` returns false for a directory). Actually, simpler: use a destination filename that's a *read-only* file — but cross-platform headache. Easiest deterministic approach: have the second entry XML name include `\0` after extracting? No — extraction happens to a guid name in staging.

A more reliable approach: use a custom destination directory we make read-only. On Linux, `chmod 0o555` on a directory prevents creating new files. But this has cross-platform issues too.

Cleanest: inject a failing `ArmazenamentoArquivos` mock. But `ArmazenamentoArquivos` is a concrete class. We'd need to either extract an interface or use a subclass.

**Decision:** add a thin virtual seam by making `CopiarPreservandoNomeAsync` overridable (mark it `virtual`). Then in the test, derive a subclass that succeeds for the first call and throws for the second.

Append:

```csharp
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
        Options.Create(opts),
        new NomeadorArquivo(),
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

    // Rollback: a.xml deve ter sido removido
    Assert.False(File.Exists(Path.Combine(_destino, "a.xml")));
    Assert.False(File.Exists(Path.Combine(_destino, "b.xml")));
    // Staging preservado
    Assert.True(Directory.Exists(Path.Combine(_staging, id)));
}

private sealed class ArmazenamentoComFalhaNoSegundo : ArmazenamentoArquivos
{
    private int _chamadas;
    public ArmazenamentoComFalhaNoSegundo(
        IOptions<ApiOptions> opts,
        NomeadorArquivo nomeador,
        ILogger<ArmazenamentoArquivos> log) : base(opts, nomeador, log) { }

    public override Task<ArquivoGravado> CopiarPreservandoNomeAsync(
        string pastaDestino, string caminhoOrigem, string nomeDesejado, CancellationToken ct = default)
    {
        _chamadas++;
        if (_chamadas == 2) throw new IOException("falha simulada na segunda copia");
        return base.CopiarPreservandoNomeAsync(pastaDestino, caminhoOrigem, nomeDesejado, ct);
    }
}
```

- [ ] **Step 2: Mark `CopiarPreservandoNomeAsync` as `virtual`**

In `src/ApiKolossusSankhya/Services/ArmazenamentoArquivos.cs`, change the method signature:

```csharp
public virtual async Task<ArquivoGravado> CopiarPreservandoNomeAsync(
```

- [ ] **Step 3: Run tests**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~rollback" --nologo`
Expected: PASS.

- [ ] **Step 4: Run full suite for regression**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --nologo`
Expected: all tests passing.

- [ ] **Step 5: Commit**

```bash
git add src/ApiKolossusSankhya/Services/ArmazenamentoArquivos.cs tests/ApiKolossusSankhya.Tests/ProcessadorZipTests.cs
git commit -m "feat: ProcessadorZip rollback on partial copy failure"
```

---

## Task 16: Update `ApiFixture` with staging path

**Files:**
- Modify: `tests/ApiKolossusSankhya.Tests/TestFixtures/ApiFixture.cs`

- [ ] **Step 1: Add staging field and config**

Replace `ApiFixture.cs` content with:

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
    public string PastaStaging { get; }
    public const string Token = "token-de-teste-xyz";

    private bool _hmlgQuebrado;

    public ApiFixture()
    {
        TempRoot = Path.Combine(Path.GetTempPath(), $"kolossus-tests-{Guid.NewGuid():N}");
        PastaProd = Path.Combine(TempRoot, "prod");
        PastaHmlg = Path.Combine(TempRoot, "hmlg");
        PastaStaging = Path.Combine(TempRoot, "_staging");
        Directory.CreateDirectory(PastaProd);
        Directory.CreateDirectory(PastaHmlg);
        Directory.CreateDirectory(PastaStaging);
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
                ["Api:Storage:PastaIntermediaria"] = PastaStaging,
                ["Api:Storage:Zip:MaxArquivos"] = "1000",
                ["Api:Storage:Zip:MaxBytesDescompactados"] = (10L * 1024L * 1024L).ToString(), // 10 MiB pra testes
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

- [ ] **Step 2: Build to verify**

Run: `dotnet build tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --nologo`
Expected: build succeeds.

- [ ] **Step 3: Commit**

```bash
git add tests/ApiKolossusSankhya.Tests/TestFixtures/ApiFixture.cs
git commit -m "test: ApiFixture configures PastaIntermediaria"
```

---

## Task 17: Wire `ProcessadorZip` in DI + startup validation

**Files:**
- Modify: `src/ApiKolossusSankhya/Program.cs`

- [ ] **Step 1: Register service and add validation**

In `src/ApiKolossusSankhya/Program.cs`, after the line `builder.Services.AddSingleton<ArmazenamentoArquivos>();` (line ~35), add:

```csharp
builder.Services.AddSingleton<ProcessadorZip>();
```

Then in the startup validation `try` block, after the `if (opts.Storage.Destinos.Count == 0)` check (line ~62), add:

```csharp
    if (string.IsNullOrWhiteSpace(opts.Storage.PastaIntermediaria))
    {
        Log.Fatal("Api:Storage:PastaIntermediaria nao configurado. Abortando startup.");
        Environment.Exit(6);
    }
    if (opts.Storage.Zip.MaxArquivos <= 0 || opts.Storage.Zip.MaxBytesDescompactados <= 0)
    {
        Log.Fatal("Api:Storage:Zip limites devem ser maiores que zero. Abortando startup.");
        Environment.Exit(7);
    }

    var stagingNorm = Path.GetFullPath(opts.Storage.PastaIntermediaria);
    foreach (var (chave, pasta) in opts.Storage.Destinos)
    {
        var destNorm = Path.GetFullPath(pasta);
        if (string.Equals(stagingNorm, destNorm, StringComparison.Ordinal))
        {
            Log.Fatal("PastaIntermediaria nao pode coincidir com destino {Chave}: {Pasta}", chave, pasta);
            Environment.Exit(8);
        }
    }

    try
    {
        Directory.CreateDirectory(opts.Storage.PastaIntermediaria);
        var sonda = Path.Combine(opts.Storage.PastaIntermediaria, $".healthcheck-{Guid.NewGuid():N}");
        File.WriteAllBytes(sonda, Array.Empty<byte>());
        File.Delete(sonda);
    }
    catch (Exception stagingEx)
    {
        Log.Fatal(stagingEx, "PastaIntermediaria {Pasta} nao gravavel.", opts.Storage.PastaIntermediaria);
        Environment.Exit(9);
    }
```

- [ ] **Step 2: Build**

Run: `dotnet build src/ApiKolossusSankhya/ApiKolossusSankhya.csproj --nologo`
Expected: build succeeds.

- [ ] **Step 3: Run full test suite**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --nologo`
Expected: all tests passing (ApiFixture from Task 16 now provides `PastaIntermediaria`, so existing endpoint tests don't break).

- [ ] **Step 4: Commit**

```bash
git add src/ApiKolossusSankhya/Program.cs
git commit -m "feat: register ProcessadorZip and validate staging at startup"
```

---

## Task 18: `UploadEndpoint` — branch on `.zip`

**Files:**
- Modify: `src/ApiKolossusSankhya/Endpoints/UploadEndpoint.cs`

- [ ] **Step 1: Replace the endpoint with the branching version**

Replace `src/ApiKolossusSankhya/Endpoints/UploadEndpoint.cs` content with:

```csharp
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
```

- [ ] **Step 2: Build**

Run: `dotnet build src/ApiKolossusSankhya/ApiKolossusSankhya.csproj --nologo`
Expected: build succeeds.

- [ ] **Step 3: Run existing UploadEndpoint tests (regression)**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~UploadEndpointTests" --nologo`
Expected: ALL pass except possibly `Upload_feliz_zip_salva_arquivo` (currently asserts `body.arquivo` ends with `.zip`; now this test sends 4 invalid bytes and the endpoint will return 400 `ZIP_INVALIDO`). Confirm this test fails — we'll fix it in Task 19.

- [ ] **Step 4: Commit**

```bash
git add src/ApiKolossusSankhya/Endpoints/UploadEndpoint.cs
git commit -m "feat: UploadEndpoint branches on .zip and maps zip exceptions"
```

---

## Task 19: Update existing zip endpoint test + add zip integration tests

**Files:**
- Modify: `tests/ApiKolossusSankhya.Tests/UploadEndpointTests.cs`

- [ ] **Step 1: Replace `Upload_feliz_zip_salva_arquivo` and add new tests**

In `tests/ApiKolossusSankhya.Tests/UploadEndpointTests.cs`:

1. Add `using` for the test fixture builder at the top (already imported via `using ApiKolossusSankhya.Tests.TestFixtures;`).

2. **Replace** the existing `Upload_feliz_zip_salva_arquivo` test (currently at line ~127-137) with:

```csharp
[Fact]
public async Task Upload_zip_com_xmls_extrai_e_retorna_lista()
{
    using var client = ClienteAutenticado();
    var zipBytes = ZipBuilder.Build(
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
    var zipBytes = ZipBuilder.Build(("readme.txt", System.Text.Encoding.UTF8.GetBytes("nada")));
    using var resp = await client.PostAsync("/api/arquivos", Form(zipBytes, "vazio.zip", destino: "PROD"));

    Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    var body = await resp.Content.ReadFromJsonAsync<ErroResponse>();
    Assert.Equal("ZIP_VAZIO", body!.codigo);
}

[Fact]
public async Task Upload_zip_com_path_traversal_retorna_400_ZIP_PATH_INVALIDO()
{
    using var client = ClienteAutenticado();
    var zipBytes = ZipBuilder.Build(("../../../tmp/evil.xml", System.Text.Encoding.UTF8.GetBytes("<x/>")));
    using var resp = await client.PostAsync("/api/arquivos", Form(zipBytes, "evil.zip", destino: "PROD"));

    Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    var body = await resp.Content.ReadFromJsonAsync<ErroResponse>();
    Assert.Equal("ZIP_PATH_INVALIDO", body!.codigo);
}
```

3. Add records at the bottom of the class (next to existing `OkResponse` and `ErroResponse`):

```csharp
private sealed record OkResponseLote(bool recebido, string destino, int quantidade, ArquivoItem[] arquivos, string id_recebimento);
private sealed record ArquivoItem(string nome, long tamanho_bytes);
```

- [ ] **Step 2: Run all UploadEndpoint tests**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --filter "FullyQualifiedName~UploadEndpointTests" --nologo`
Expected: all passing.

- [ ] **Step 3: Run full suite**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --nologo`
Expected: all tests passing.

- [ ] **Step 4: Commit**

```bash
git add tests/ApiKolossusSankhya.Tests/UploadEndpointTests.cs
git commit -m "test: zip extraction integration tests"
```

---

## Task 20: Update `appsettings.json` template

**Files:**
- Modify: `src/ApiKolossusSankhya/appsettings.json`

- [ ] **Step 1: Replace contents**

Replace `src/ApiKolossusSankhya/appsettings.json` with:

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
      "ExtensoesPermitidas": [".xml", ".zip"],
      "PastaIntermediaria": "./storage/_staging",
      "Zip": {
        "MaxArquivos": 1000,
        "MaxBytesDescompactados": 2147483648
      }
    },
    "Logging": {
      "Path": "./logs"
    }
  }
}
```

- [ ] **Step 2: Run full suite**

Run: `dotnet test tests/ApiKolossusSankhya.Tests/ApiKolossusSankhya.Tests.csproj --nologo`
Expected: all tests passing.

- [ ] **Step 3: Commit**

```bash
git add src/ApiKolossusSankhya/appsettings.json
git commit -m "chore: appsettings template includes staging and zip limits"
```

---

## Task 21: Update README

**Files:**
- Modify: `README.md`

- [ ] **Step 1: Inspect current README**

Run: `wc -l README.md && grep -n -E "^(##|###)" README.md`
Read the section on configuration and the section on the HTTP contract to find the right insertion points.

- [ ] **Step 2: Update configuration section**

In the README section that describes `Api:Storage` (look for the JSON block showing `Destinos`, `DestinoPadrao`, etc.), add the two new fields. Use exactly this snippet right after `ExtensoesPermitidas`:

```text
- `Storage:PastaIntermediaria` — pasta usada como staging para uploads de `.zip`. Obrigatório. Não pode coincidir com nenhum destino.
- `Storage:Zip:MaxArquivos` — limite de entries por zip (default 1000). Excedeu → 400 `ZIP_MUITOS_ARQUIVOS`.
- `Storage:Zip:MaxBytesDescompactados` — limite total descompactado em bytes (default 2147483648 = 2 GiB). Excedeu → 400 `ZIP_MUITO_GRANDE_DESCOMPACTADO`.
```

- [ ] **Step 3: Update HTTP contract section**

In the section describing `POST /api/arquivos`, add (after the existing 200 response example):

````text
**Resposta 200 — upload de `.zip` (extração de XMLs):**

```json
{
  "recebido": true,
  "destino": "PROD",
  "id_recebimento": "uuid...",
  "quantidade": 2,
  "arquivos": [
    { "nome": "nfe_x.xml", "tamanho_bytes": 4321 },
    { "nome": "nfe_y.xml", "tamanho_bytes": 4322 }
  ]
}
```

Critério para o cliente distinguir: presença de `arquivos` (lista) → upload de zip; presença de `arquivo` (string) → XML único.

**Códigos de erro adicionais (zip):**

| HTTP | `codigo` | Quando |
|---|---|---|
| 400 | `ZIP_INVALIDO` | Não é um zip válido / corrompido |
| 400 | `ZIP_MUITOS_ARQUIVOS` | Mais entries que `Zip.MaxArquivos` |
| 400 | `ZIP_MUITO_GRANDE_DESCOMPACTADO` | Total descompactado > `Zip.MaxBytesDescompactados` |
| 400 | `ZIP_PATH_INVALIDO` | Entry com path traversal (zip-slip) |
| 400 | `ZIP_VAZIO` | Zip válido, mas sem nenhum `.xml` |
| 500 | `ERRO_IO` | Falha na cópia (rollback executado, staging preservado para investigação). Inclui `id_recebimento`. |
````

- [ ] **Step 4: Commit**

```bash
git add README.md
git commit -m "docs: README covers zip extraction config, response, and error codes"
```

---

## Task 22: Final verification — full publish and test

- [ ] **Step 1: Run full test suite**

Run: `dotnet test --nologo`
Expected: all tests passing.

- [ ] **Step 2: Build Release for Linux**

Run: `dotnet publish src/ApiKolossusSankhya -c Release -r linux-x64 --self-contained -o dist/linux --nologo 2>&1 | tail -5`
Expected: `Compilação com êxito` — no errors.

- [ ] **Step 3: Build Release for Windows**

Run: `dotnet publish src/ApiKolossusSankhya -c Release -r win-x64 --self-contained -o dist/windows --nologo 2>&1 | tail -5`
Expected: `Compilação com êxito` — no errors.

- [ ] **Step 4: Smoke test locally**

Start the Linux build pointing at temp dirs:

```bash
mkdir -p /tmp/api-smoke/{prod,hmlg,_staging,logs}
ASPNETCORE_URLS=http://127.0.0.1:5050 \
  Api__Token=smoke \
  Api__Storage__DestinoPadrao=PROD \
  Api__Storage__Destinos__PROD=/tmp/api-smoke/prod \
  Api__Storage__Destinos__HMLG=/tmp/api-smoke/hmlg \
  Api__Storage__PastaIntermediaria=/tmp/api-smoke/_staging \
  Api__Logging__Path=/tmp/api-smoke/logs \
  ./dist/linux/ApiKolossusSankhya &

sleep 2
# Build a small zip and POST it
( cd /tmp && mkdir -p zsmoke && echo '<a/>' > zsmoke/a.xml && echo '<b/>' > zsmoke/b.xml && (cd zsmoke && zip ../smoke.zip a.xml b.xml) )
curl -s -X POST -H "Authorization: Bearer smoke" -F "file=@/tmp/smoke.zip" http://127.0.0.1:5050/api/arquivos | head -1
ls /tmp/api-smoke/prod
# Stop
pkill -f ApiKolossusSankhya
```

Expected:
- HTTP response: `{"recebido":true,"destino":"PROD","id_recebimento":"...","quantidade":2,"arquivos":[{"nome":"a.xml",...},{"nome":"b.xml",...}]}`
- `/tmp/api-smoke/prod` contains `a.xml` and `b.xml`.
- `/tmp/api-smoke/_staging` is empty (cleaned up on success).

- [ ] **Step 5: No further commit needed** — verification only.

---

## Out of scope / non-goals

- Asynchronous extraction queue (everything happens in-request).
- Background cleanup of failed staging — operator removes manually.
- `.tar.gz`, `.7z`, or other archive formats.
- Nested zips — `.zip` entries inside the zip are filtered out as non-`.xml`.
- XML schema or chave-de-acesso validation.
