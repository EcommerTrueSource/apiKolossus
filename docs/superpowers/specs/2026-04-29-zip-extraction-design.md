# Extração de ZIP no upload de arquivos

**Data:** 2026-04-29
**Projeto:** `ApiKolossusSankhya`
**Estende:** `2026-04-24-api-kolossus-sankhya-design.md` (revoga o item "Processamento do conteúdo do arquivo... extração de ZIP" da lista "Fora").

## 1. Objetivo

Quando o cliente faz upload de um arquivo `.zip`, a API deve extrair os XMLs contidos nele e gravar cada um, individualmente, no destino configurado. Uploads de XML único (`.xml`) seguem o fluxo atual sem alteração.

## 2. Escopo

**Dentro:**
- Detecção do tipo (`.xml` vs `.zip`) e roteamento condicional para o processador adequado.
- Pasta intermediária (staging) configurável onde o zip é gravado e extraído antes de copiar pro destino final.
- Validações de segurança contra zip-bomb (limite de arquivos e bytes descompactados) e zip-slip (entries com path traversal).
- Filtragem: só XMLs vão pro destino; demais arquivos do zip são ignorados silenciosamente, com log de aviso.
- Atomicidade: ou todos os XMLs do zip vão pro destino, ou nenhum (rollback em caso de falha).
- Cópia que preserva o nome original do arquivo dentro do zip, com sufixo `_2`, `_3` em caso de colisão no destino.
- Resposta JSON com lista de arquivos gravados quando o upload é zip.
- Limpeza do staging em sucesso; preservação do staging em falha (para investigação).
- Testes unitários cobrindo happy path, validações, rollback e colisão.

**Fora:**
- Decompressão de outros formatos (`.tar.gz`, `.7z`, etc.).
- Validação semântica do conteúdo XML (schema, assinatura, chave de acesso).
- Zip dentro de zip (nested) — se um entry for `.zip`, ele é ignorado por não ser `.xml`.
- Limpeza programada do staging em casos de falha — fica para operador remover manualmente.
- Encaminhamento ou processamento dos XMLs depois de gravados.

## 3. Decisões e justificativas

| Decisão | Valor | Justificativa |
|---|---|---|
| Conteúdo aceito do zip | só `.xml` | Caso de uso é envio de NF-e/CT-e em lote |
| Extensões não-XML dentro do zip | ignoradas com log de aviso | Cliente não precisa saber se um manifest extra veio junto |
| Nome final do XML extraído | nome original do entry | NF-e/CT-e usam o filename como chave de acesso; renomear quebra integrações downstream |
| Estrutura de pastas dentro do zip | flatten | Lotes vêm flat na prática; se vier subpasta, achata |
| Localização do staging | configurável (`Storage:PastaIntermediaria`) | Mesma volume do destino → move atômico; explícito para auditoria |
| Limpeza do staging em sucesso | apaga tudo | Sem retrabalho de housekeeping |
| Comportamento em falha | tudo-ou-nada (rollback total) | Idempotência: cliente reenvia o zip inteiro sem ambiguidade |
| Staging em falha | preservado | Investigação cruzando com `id_recebimento` no log |
| Forma da resposta zip | lista `arquivos` + `quantidade` | Simétrico com upload de XML único (uma lista de 1 item conceitualmente) |

## 4. Arquitetura

### 4.1 Componentes

**Novos:**
- `Services/ProcessadorZip.cs` — orquestra grava-staging → valida → extrai → copia atômico → limpa.
- `Config/ZipOptions.cs` — `MaxArquivos` (default 1000), `MaxBytesDescompactados` (default 2 GiB).
- `Services/Exceptions/` (ou inline em `ProcessadorZip.cs`) — exceções tipadas: `ZipInvalidoException`, `ZipMuitosArquivosException`, `ZipMuitoGrandeException`, `ZipPathInvalidoException`, `ZipVazioException`.

**Modificados:**
- `Config/StorageOptions.cs` — adiciona `PastaIntermediaria` (string) e `Zip` (`ZipOptions`).
- `Services/ArmazenamentoArquivos.cs` — adiciona `CopiarPreservandoNomeAsync(pastaDestino, source, nomeDesejado, ct)` (cópia atômica com sufixo de colisão) e `ResolverPastaDestino(chave)` (getter público da pasta a partir da chave).
- `Endpoints/UploadEndpoint.cs` — após validar tamanho/extensão/destino, se extensão for `.zip` chama `ProcessadorZip.ProcessarAsync(...)`; senão mantém o fluxo atual.
- `appsettings.json` — bloco `Storage:PastaIntermediaria` e `Storage:Zip`.
- `Program.cs` — registra `ProcessadorZip` no DI; valida no startup que `PastaIntermediaria` está configurada, é gravável, e não coincide com nenhum destino.

### 4.2 Interfaces

```csharp
public sealed record ResultadoLote(
    string IdRecebimento,
    string DestinoChave,
    IReadOnlyList<ArquivoGravado> Arquivos);

public sealed record ArquivoGravado(string NomeFinal, long TamanhoBytes);

public sealed class ProcessadorZip
{
    public Task<ResultadoLote> ProcessarAsync(
        Stream zipStream,
        string chaveDestino,
        string idRecebimento,
        CancellationToken ct = default);
}
```

`ArmazenamentoArquivos` ganha:

```csharp
public string ResolverPastaDestino(string chave);

public Task<ArquivoGravado> CopiarPreservandoNomeAsync(
    string pastaDestino,
    string caminhoOrigem,
    string nomeDesejado,
    CancellationToken ct = default);
```

### 4.3 Fluxo de execução

**Happy path:**
1. Endpoint valida `Content-Type`, tamanho, extensão `.zip`, destino. Resolve `chaveDestino` e `pastaDestino`.
2. Endpoint gera `idRecebimento` (Guid em formato `D`) e chama `ProcessadorZip.ProcessarAsync(stream, chaveDestino, idRecebimento, ct)`.
3. Cria `{PastaIntermediaria}/{idRecebimento}/` e grava o stream como `original.zip` (streaming, `FileStream` `CreateNew`, buffer 81920).
4. Abre o zip com `ZipFile.OpenRead`. **Validações** (sem extrair):
   - `entries.Count(e => !é-diretório) > MaxArquivos` → `ZipMuitosArquivosException`.
   - `sum(entry.Length) > MaxBytesDescompactados` → `ZipMuitoGrandeException`.
   - Pra cada entry: normaliza `stagingNorm = Path.GetFullPath(staging)` e `alvoNorm = Path.GetFullPath(Path.Combine(staging, entry.FullName))`; se `alvoNorm` não começa com `stagingNorm + Path.DirectorySeparatorChar`, é `ZipPathInvalidoException`.
5. **Filtragem**: itera entries, pula diretórios; pra arquivos, se extensão != `.xml` (case-insensitive), loga `_log.LogWarning("Ignorando entry não-XML: {Nome}", entry.FullName)` e pula.
6. **Sem XML restante** → `ZipVazioException`.
7. **Extração**: pra cada XML, extrai pra `{staging}/extraido/{guidInterno}.xml`. Mantém map `nomeOriginal -> caminhoStaging`. O `guidInterno` evita colisão dentro do staging quando o zip tem dois XMLs com mesmo basename em pastas diferentes.
8. **Cópia atômica**: pra cada item do map, chama `armaz.CopiarPreservandoNomeAsync(pastaDestino, caminhoStaging, nomeOriginal, ct)`. Acumula `arquivosCopiados: List<(string nomeFinal, long tamanho)>`.
9. **Sucesso**: `Directory.Delete({staging}/{idRecebimento}/, recursive: true)`. Retorna `ResultadoLote`.

**Falhas:**
- **Zip corrompido** (passos 4-5 throw `InvalidDataException`): nada copiado ainda, staging mantido. Endpoint → 400 `ZIP_INVALIDO`.
- **Limite excedido** (passos 4-5): staging mantido, endpoint → 400 com código apropriado.
- **Zip-slip detectado**: staging mantido, endpoint → 400 `ZIP_PATH_INVALIDO`.
- **Zip vazio** (após filtro): staging mantido (operador investiga), endpoint → 400 `ZIP_VAZIO`.
- **Falha I/O na cópia** (passo 8): captura, itera `arquivosCopiados` e `File.Delete` cada um (best-effort, falhas logadas como warning, não param o rollback). Staging mantido. Re-throw → endpoint → 500 `ERRO_IO` com `id_recebimento` no JSON.
- **`CancellationToken` disparado**: igual falha I/O.

**Garantias:**
- Idempotência por upload: ou todos os XMLs vão, ou nenhum.
- Em falha, `id_recebimento` no log e na resposta aponta exatamente pra subpasta de staging preservada.
- Streaming end-to-end: zip nunca carregado inteiro em memória.

### 4.4 Algoritmo de `CopiarPreservandoNomeAsync`

```
candidato = nomeDesejado
tentativa = 1
loop:
    caminhoFinal = Path.Combine(pastaDestino, candidato)
    try:
        usar FileStream com FileMode.CreateNew para criar caminhoFinal
        copiar bytes de caminhoOrigem para o stream
        return (candidato, tamanhoCopiado)
    catch IOException quando arquivo já existe:
        tentativa += 1
        candidato = "{base}_{tentativa}{ext}"   # base = sem extensão, ext = inclui o ponto
        continue
```

Justificativa do `FileMode.CreateNew`: garante atomicidade — duas requisições concorrentes não criam o mesmo arquivo, a perdedora pega `IOException` e tenta o próximo sufixo.

Limite de tentativas: 1000. Acima disso, `IOException("Não foi possível resolver colisão de nome após 1000 tentativas")`.

## 5. Configuração

### 5.1 Novos campos em `appsettings.json`

```json
{
  "Api": {
    "Storage": {
      "Destinos": { "PROD": "./storage/prod", "HMLG": "./storage/hmlg" },
      "DestinoPadrao": "PROD",
      "MaxFileSizeMB": 500,
      "ExtensoesPermitidas": [".xml", ".zip"],
      "PastaIntermediaria": "./storage/_staging",
      "Zip": {
        "MaxArquivos": 1000,
        "MaxBytesDescompactados": 2147483648
      }
    }
  }
}
```

### 5.2 Validação no startup

No mesmo bloco do `Program.cs` que valida `Token` e `Destinos`:
- `Storage:PastaIntermediaria` não pode ser vazio → `Environment.Exit(5)` com mensagem clara.
- `Zip.MaxArquivos > 0` e `Zip.MaxBytesDescompactados > 0`.
- `Directory.CreateDirectory(PastaIntermediaria)` + sanity-check de escrita (cria/apaga arquivo sonda, igual `VerificarSaudeDestinos`). Falha → exit 5.
- `PastaIntermediaria` (caminho normalizado) não pode coincidir com nenhum valor de `Destinos` → exit 5.

### 5.3 Defaults

- `Zip.MaxArquivos`: 1000 (ausência no `appsettings` usa o default).
- `Zip.MaxBytesDescompactados`: 2 GiB (idem).
- `PastaIntermediaria`: **sem default** — campo obrigatório, igual `Destinos`.

### 5.4 Atualizações em outros artefatos

- `appsettings.template.json` (se existir): adicionar os novos campos.
- `README.md`: seção de configuração e seção de contrato HTTP atualizadas.
- `systemd` unit e scripts Windows: nenhuma mudança (não tocam em config).

## 6. Contrato HTTP

### 6.1 Request

Inalterado: `POST /api/arquivos`, `multipart/form-data` com campo `file` (XML ou ZIP), opcional `destino` no form ou header `X-Destino`.

### 6.2 Response 200 — XML único (inalterado)

```json
{
  "recebido": true,
  "arquivo": "20260429_153012_a1b2c3d4.xml",
  "destino": "PROD",
  "tamanho_bytes": 12345,
  "id_recebimento": "uuid..."
}
```

### 6.3 Response 200 — ZIP (novo)

```json
{
  "recebido": true,
  "destino": "PROD",
  "id_recebimento": "uuid...",
  "quantidade": 10,
  "arquivos": [
    { "nome": "nfe_35260415000.xml",   "tamanho_bytes": 4321 },
    { "nome": "nfe_35260415000_2.xml", "tamanho_bytes": 4322 }
  ]
}
```

Critério de discriminação para o cliente: presença de `arquivos` (lista) vs `arquivo` (string). Documentado no README.

### 6.4 Códigos de erro

| HTTP | `codigo` | Quando |
|---|---|---|
| 400 | `ZIP_INVALIDO` | Não é um zip válido / central directory corrompido |
| 400 | `ZIP_MUITOS_ARQUIVOS` | `entries > MaxArquivos`. Mensagem inclui o limite |
| 400 | `ZIP_MUITO_GRANDE_DESCOMPACTADO` | `sum(entry.Length) > MaxBytesDescompactados` |
| 400 | `ZIP_PATH_INVALIDO` | Entry com path que escapa do staging (zip-slip) |
| 400 | `ZIP_VAZIO` | Zip válido mas sem nenhum `.xml` (depois da filtragem) |
| 500 | `ERRO_IO` | Falha de disco. Resposta inclui `id_recebimento` |

Erro 500 no rollback inclui o id pra cruzar com staging:
```json
{ "erro": "Erro ao processar zip", "codigo": "ERRO_IO", "id_recebimento": "uuid..." }
```

## 7. Testes

### 7.1 `ProcessadorZipTests.cs` (novo)

Constrói zips em memória com `ZipArchive` em pastas temp.

| Cenário | Setup | Expectativa |
|---|---|---|
| Happy path flat | 3 entries `.xml` na raiz | 3 arquivos no destino, staging removido, resultado tem 3 itens |
| Subpastas — flatten | `a/x.xml`, `b/y.xml` | 2 arquivos no destino sem subpastas |
| Filtra não-XML | `nf.xml`, `leia.txt`, `manifest.json` | 1 arquivo no destino, warning logado, sucesso |
| Zip vazio (após filtro) | só `.pdf` | `ZipVazioException`, staging mantido |
| Colisão de nome | 2 entries com mesmo basename em pastas diferentes | destino tem `nf.xml` e `nf_2.xml` |
| Limite — muitos arquivos | `MaxArquivos=2`, zip com 3 XMLs | `ZipMuitosArquivosException`, nada copiado |
| Limite — descompactado grande | `MaxBytesDescompactados=1KB`, total 2KB | `ZipMuitoGrandeException` |
| Zip-slip | entry `../../../tmp/evil.xml` | `ZipPathInvalidoException` |
| Zip corrompido | bytes inválidos | `ZipInvalidoException` |
| Rollback parcial | injeta falha no 2º `Move` | 1º arquivo apagado do destino, staging mantido, throw |
| Diretório vazio | só entry `pasta/` (diretório) | `ZipVazioException` |

### 7.2 `ArmazenamentoArquivosTests.cs` (adicionar)

| Cenário | Expectativa |
|---|---|
| `CopiarPreservandoNomeAsync` sem colisão | grava com nome desejado |
| `CopiarPreservandoNomeAsync` com 1 colisão | grava como `nome_2.xml` |
| `CopiarPreservandoNomeAsync` com 3 colisões | grava como `nome_4.xml` |

### 7.3 Integration test (se já houver `WebApplicationFactory`)

POST de zip real → 200 + JSON na forma certa + arquivos no destino.

### 7.4 Não testado (deliberado)

- Comportamento de `ZipFile.OpenRead` em zips perfeitamente válidos (BCL).
- Performance / concorrência.

## 8. Plano de rollout

1. Implementar com testes verdes.
2. Atualizar `appsettings.json` em produção e homologação para incluir `PastaIntermediaria` (e `Zip` se quiser sobrescrever defaults).
3. Garantir que a pasta intermediária existe e é gravável pelo usuário do serviço.
4. Re-publicar binário (`dotnet publish` para `linux-x64` e `win-x64`) e substituir nos hosts.
5. Reiniciar o serviço.
6. Smoke test: enviar um zip pequeno com 2 XMLs e validar resposta + arquivos no destino.
