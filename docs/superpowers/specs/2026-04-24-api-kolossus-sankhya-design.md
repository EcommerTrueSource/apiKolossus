# API Kolossus Sankhya — Recebimento de Arquivos

**Data:** 2026-04-24
**Projeto:** `ApiKolossusSankhya`
**Stack:** .NET 8 + ASP.NET Core Minimal API

## 1. Objetivo

Construir uma API HTTP multiplataforma (Windows e Linux) que recebe arquivos XML ou ZIP enviados por um ERP (Sankhya, via addon Kolossus) e os armazena em disco. Após gravar, retorna confirmação de recebimento.

A API é contraparte do envio descrito em `estoque-virtual/docs/superpowers/specs/2026-04-24-kolossus-exportacao-ctes-design.md` (lado do Sankhya). O contrato desse spec é base de compatibilidade.

## 2. Escopo

**Dentro:**
- Endpoint HTTP `POST /api/arquivos` que aceita `multipart/form-data`.
- Endpoint `GET /health` para monitoramento.
- Autenticação via `Authorization: Bearer <token>` estático em config.
- Armazenamento em disco com destino configurável via allowlist (chave -> caminho) em `appsettings.json`.
- Suporte a caminhos Windows (`D:\...`, UNC `\\servidor\share`) e Linux (`/var/...`, `/mnt/...`).
- Log estruturado em arquivo rotativo + console via Serilog.
- Build self-contained para `linux-x64` e `win-x64` (binário único, sem runtime instalado).
- Instruções de deploy para systemd (Linux) e Windows Service.
- Testes automatizados (xUnit + WebApplicationFactory).

**Fora:**
- Persistência em banco de dados.
- Dashboard, UI, ou endpoints de consulta/listagem.
- Processamento do conteúdo do arquivo (parse de XML, extração de ZIP).
- Encaminhamento a outros serviços/filas.
- Retentativa de recebimento (se a API cair, o cliente re-posta).
- Rate limiting, TLS, firewall -- responsabilidade do reverse proxy (Nginx/IIS) na frente.
- Limpeza automática de arquivos antigos.

## 3. Arquitetura

### 3.1 Estrutura de pastas

```
ApiKolossusSankhya/
├── src/
│   └── ApiKolossusSankhya/
│       ├── Program.cs                     (bootstrap + endpoints)
│       ├── Endpoints/
│       │   ├── UploadEndpoint.cs          (POST /api/arquivos)
│       │   └── HealthEndpoint.cs          (GET /health)
│       ├── Services/
│       │   └── ArmazenamentoArquivos.cs   (gravacao em disco + nomeacao)
│       ├── Auth/
│       │   └── BearerTokenMiddleware.cs   (validacao do Authorization)
│       ├── Config/
│       │   ├── ApiOptions.cs              (bind de appsettings)
│       │   └── StorageOptions.cs
│       ├── appsettings.json
│       ├── appsettings.Production.json    (template, nao versionar com segredos reais)
│       └── ApiKolossusSankhya.csproj
├── tests/
│   └── ApiKolossusSankhya.Tests/
│       ├── UploadEndpointTests.cs
│       ├── HealthEndpointTests.cs
│       ├── ArmazenamentoArquivosTests.cs
│       ├── TestFixtures/
│       └── ApiKolossusSankhya.Tests.csproj
├── docs/
│   └── superpowers/specs/                 (este documento)
├── deploy/
│   ├── linux/api-kolossus.service         (unit systemd)
│   └── windows/install-service.cmd        (script sc.exe)
├── ApiKolossusSankhya.sln
└── README.md
```

### 3.2 Fluxo de request

```
Cliente (Sankhya)
     |
     v
+----------------------------+
| BearerTokenMiddleware      |  401 se token invalido
+-------------+--------------+
              |
              v
+----------------------------+
| UploadEndpoint             |
|  - valida campos           |  400/413/415 conforme caso
|  - resolve destino         |
+-------------+--------------+
              |
              v
+----------------------------+
| ArmazenamentoArquivos      |
|  - gera nome unico         |
|  - streaming pro disco     |
|  - apaga parcial em erro   |
+-------------+--------------+
              |
              v
     Response 200 JSON
```

## 4. Configuracao

### 4.1 `appsettings.json`

```json
{
  "Api": {
    "Token": "coloque-um-token-aqui",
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
      "Http": { "Url": "http://0.0.0.0:8080" }
    }
  }
}
```

### 4.2 Exemplo de override por ambiente

**Windows** (`appsettings.Production.json` ao lado do `.exe`):
```json
{
  "Api": {
    "Token": "xxxxxxxxxxxxxxxxxxxx",
    "Storage": {
      "Destinos": {
        "PROD":    "D:\\Kolossus\\prod",
        "HMLG":    "D:\\Kolossus\\hmlg",
        "FILIAL1": "\\\\servidor-nas\\compartilhamento\\ctes"
      }
    }
  }
}
```

**Linux** (via env vars no systemd unit, ver secao 9.1):
```
Api__Token=xxxxxxxxxxxxxxxxxxxx
Api__Storage__Destinos__PROD=/var/lib/kolossus/prod
Api__Storage__Destinos__HMLG=/var/lib/kolossus/hmlg
```

### 4.3 Precedencia

`env vars > appsettings.<Environment>.json > appsettings.json` (comportamento padrao do ASP.NET Core).

### 4.4 Validacao de startup

Ao iniciar, `ArmazenamentoArquivos` executa para cada destino:
1. Resolve caminho absoluto (relativo -> baseado no diretorio do binario).
2. `Directory.CreateDirectory` (idempotente).
3. Grava e apaga um arquivo `.healthcheck` para testar permissao de escrita.

Se `Api:Token` estiver vazio ou **nenhum** destino passar no check, o processo encerra com exit code != 0 e log FATAL. Se *alguns* destinos falharem mas outros estiverem ok, a API sobe, loga WARN e o `/health` retorna `degraded`.

## 5. Contrato HTTP

### 5.1 `POST /api/arquivos`

**Headers:**

| Header | Obrigatorio | Descricao |
|---|---|---|
| `Authorization: Bearer <token>` | sim | Token estatico, comparacao via `CryptographicOperations.FixedTimeEquals`. |
| `Content-Type: multipart/form-data; boundary=...` | sim | Padrao multipart. |
| `X-Destino: <chave>` | nao | Fallback: campo multipart `destino`, depois `DestinoPadrao`. |

**Body (multipart):**

| Campo | Tipo | Obrigatorio | Descricao |
|---|---|---|---|
| `file` | binary | sim | XML ou ZIP. `filename` do `Content-Disposition` e usado apenas para extrair a extensao. |
| `destino` | text | nao | Chave da allowlist (`Api:Storage:Destinos`). |
| `metadata` | text/json | nao | Aceito e ignorado (compatibilidade com o envio atual do Sankhya). |

### 5.2 Validacoes (ordem)

1. `Authorization` presente e token confere -> senao `401 Unauthorized`.
2. `file` presente -> senao `400` com `{"erro":"Campo 'file' obrigatorio","codigo":"FILE_AUSENTE"}`.
3. Tamanho do `file` <= `MaxFileSizeMB` -> senao `413 Payload Too Large`.
4. Extensao em `ExtensoesPermitidas` (case-insensitive) -> senao `415 Unsupported Media Type`.
5. Resolver destino: campo multipart `destino` > header `X-Destino` > `DestinoPadrao`. Chave inexistente -> `400` com `codigo: DESTINO_INVALIDO`.

### 5.3 Gravacao

- Nome final: `<yyyyMMdd_HHmmss>_<uuid8>.<ext>`
  Ex: `20260424_153022_a1b2c3d4.zip`
- `uuid8` = primeiros 8 caracteres de um `Guid.NewGuid().ToString("N")` (evita colisao mesmo com mesmo segundo).
- Extensao preservada do `filename` original (normalizada para minuscula).
- Streaming direto `IFormFile.OpenReadStream()` -> `FileStream` (buffer 81920 bytes). **Nunca** carrega o arquivo inteiro em memoria.
- Em caso de excecao durante a escrita: `Files.Delete` do arquivo parcial no `catch`, re-lanca a excecao para virar `500`.

### 5.4 Response

**200 OK:**
```json
{
  "recebido": true,
  "arquivo": "20260424_153022_a1b2c3d4.zip",
  "destino": "PROD",
  "tamanho_bytes": 45231,
  "id_recebimento": "a1b2c3d4-e5f6-7890-abcd-ef1234567890"
}
```

`id_recebimento` = `Guid.NewGuid()` completo (o mesmo cujo prefixo vira `uuid8` do nome).

**Erros (4xx/5xx):**
```json
{ "erro": "mensagem humana", "codigo": "CODIGO_MAQUINA" }
```

Codigos: `TOKEN_INVALIDO`, `FILE_AUSENTE`, `FILE_MUITO_GRANDE`, `EXTENSAO_INVALIDA`, `DESTINO_INVALIDO`, `ERRO_IO`.

### 5.5 `GET /health`

**200 OK** se a API esta de pe:
```json
{ "status": "ok", "versao": "1.0.0" }
```

**200 OK** com detalhamento se algum destino esta quebrado:
```json
{
  "status": "degraded",
  "versao": "1.0.0",
  "destinos": {
    "PROD": "ok",
    "HMLG": "erro: acesso negado"
  }
}
```

O health check nao requer `Authorization` (para permitir monitoramento externo sem compartilhar segredo).

## 6. Seguranca

- **Token**: estatico, comparacao em tempo constante. Rotacionado manualmente via `appsettings`/env var.
- **Allowlist de destinos**: elimina path traversal. Cliente nunca fornece caminho -- so chave pre-aprovada.
- **Sanitizacao do `filename`**: a extensao e extraida e validada; o nome do arquivo salvo NAO reutiliza nenhuma parte do nome original enviado pelo cliente. Nome no disco e 100% gerado pela API.
- **Sem logging de token**: apenas primeiros 6 caracteres em caso de falha de auth.
- **Sem logging de conteudo**: nunca loga bytes do arquivo nem o JSON `metadata`.
- **TLS**: nao e responsabilidade da API. Recomenda-se reverse proxy (Nginx/IIS) na frente com TLS terminado la.
- **Firewall/IP allowlist**: tambem no proxy.

## 7. Logging

**Serilog** com dois sinks:
- **Console** -- capturado automaticamente por systemd/journal no Linux e Event Log no Windows.
- **Arquivo rotativo** -- `<Api:Logging:Path>/api-YYYYMMDD.log`, JSON estruturado, retencao 30 dias, rolagem em 50MB.

Eventos logados:

| Evento | Nivel | Campos |
|---|---|---|
| Startup OK | INFO | versao, destinos validados, porta |
| Startup falhou (nenhum destino gravavel / token vazio) | FATAL | motivo |
| Request recebido | INFO | `traceId`, IP origem, destino escolhido, `filename` recebido, tamanho |
| Arquivo salvo | INFO | `traceId`, caminho final, `idRecebimento` |
| Erro de autenticacao | WARN | IP, primeiros 6 chars do token recebido |
| Erro de validacao (400/413/415) | WARN | `traceId`, codigo |
| Erro de I/O ao gravar | ERROR | `traceId`, stacktrace, caminho tentado |

`traceId` = `Activity.Current.TraceId` do ASP.NET Core (W3C), correlaciona request -> log -> resposta.

Nao logado: token completo, conteudo do arquivo, campo `metadata`.

## 8. Testes

**xUnit** + `Microsoft.AspNetCore.Mvc.Testing` (`WebApplicationFactory`).

Os testes sobem a API em memoria, usam pasta temporaria `<tmp>/kolossus-tests-<guid>/` como storage e limpam no `Dispose`.

### 8.1 `UploadEndpointTests`

- POST sem `Authorization` -> 401.
- POST com token errado -> 401.
- POST sem campo `file` -> 400, codigo `FILE_AUSENTE`.
- POST com arquivo > `MaxFileSizeMB` -> 413.
- POST com extensao `.exe` -> 415.
- POST com `destino` inexistente -> 400, codigo `DESTINO_INVALIDO`.
- POST feliz (XML) -> 200, arquivo presente em `<destino>/<nome-gerado>.xml`, conteudo bate.
- POST feliz (ZIP) -> 200, arquivo presente e conteudo bate.
- POST com `metadata` JSON presente -> ignorado, arquivo salvo igual.
- POST sem `destino` e sem header -> usa `DestinoPadrao`.
- Campo multipart `destino=HMLG` prevalece sobre header `X-Destino: PROD` (regra: campo > header > padrao).
- Response contem `id_recebimento` valido (Guid parseavel).

### 8.2 `ArmazenamentoArquivosTests`

- Gera nomes unicos em dois `GravarAsync` concorrentes com mesmo timestamp.
- Cria pasta de destino se nao existir.
- Em caso de excecao no meio da escrita, arquivo parcial nao permanece no disco.
- Extensao normalizada para minuscula (`.XML` -> `.xml`).

### 8.3 `HealthEndpointTests`

- Todos os destinos ok -> 200 `status: ok`.
- Um destino com permissao negada -> 200 `status: degraded` + detalhe do destino quebrado.
- Health check nao exige `Authorization`.

## 9. Deploy

### 9.1 Build

```bash
# Linux
dotnet publish src/ApiKolossusSankhya -c Release -r linux-x64 --self-contained -o dist/linux

# Windows (pode rodar do Linux tambem, cross-compile nativo)
dotnet publish src/ApiKolossusSankhya -c Release -r win-x64 --self-contained -o dist/windows
```

Saida: binario unico (~70MB) + `appsettings.json`. `logs/` e `storage/` sao criados em runtime.

### 9.2 Linux -- systemd

`/etc/systemd/system/api-kolossus.service`:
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
Environment=Api__Token=xxxxxxxxxxxxxxxxxxxx
Environment=Api__Storage__Destinos__PROD=/var/lib/kolossus/prod
Environment=Api__Storage__Destinos__HMLG=/var/lib/kolossus/hmlg

[Install]
WantedBy=multi-user.target
```

Comandos:
```bash
sudo useradd -r -s /usr/sbin/nologin kolossus
sudo mkdir -p /opt/api-kolossus /var/lib/kolossus/prod /var/lib/kolossus/hmlg
sudo chown -R kolossus:kolossus /var/lib/kolossus
sudo cp dist/linux/* /opt/api-kolossus/
sudo cp deploy/linux/api-kolossus.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now api-kolossus
sudo journalctl -u api-kolossus -f
```

### 9.3 Windows -- Windows Service

`Program.cs` chama `builder.Host.UseWindowsService()` (pacote `Microsoft.Extensions.Hosting.WindowsServices`). Detecta automaticamente se esta rodando como servico ou console.

Instalacao:
```cmd
sc create ApiKolossus binPath= "D:\api-kolossus\ApiKolossusSankhya.exe" start= auto DisplayName= "API Kolossus Sankhya"
sc description ApiKolossus "Recebimento de arquivos do addon Kolossus Sankhya"
sc start ApiKolossus
```

Config sensivel via `appsettings.Production.json` (ao lado do `.exe`) ou `setx /M Api__Token "..."`.

Logs: Event Viewer (via `Microsoft.Extensions.Logging.EventLog`) + arquivos rotativos do Serilog em `<pasta do exe>\logs\`.

### 9.4 Reverse proxy (recomendado em producao)

Kestrel roda sozinho, mas em producao coloca-se um proxy na frente:
- **Linux**: Nginx com `proxy_pass http://127.0.0.1:8080`, TLS via Let's Encrypt, `client_max_body_size` >= `MaxFileSizeMB`.
- **Windows**: IIS com modulo ASP.NET Core Hosting, ou Kestrel direto com cert `.pfx`.

Fora do escopo do codigo da API -- documentar no README.

## 10. Checklist de entrega

- [ ] `ApiKolossusSankhya.sln` + projetos `src/` e `tests/`.
- [ ] `Program.cs` com Serilog, `UseWindowsService`, endpoints `/api/arquivos` e `/health`.
- [ ] `BearerTokenMiddleware` com `FixedTimeEquals`.
- [ ] `ArmazenamentoArquivos` com streaming, naming, cleanup em erro.
- [ ] `ApiOptions` + `StorageOptions` com bind + validacao de startup.
- [ ] `appsettings.json` template com destinos de exemplo.
- [ ] Testes xUnit cobrindo os cenarios das secoes 8.1-8.3.
- [ ] `deploy/linux/api-kolossus.service` + `deploy/windows/install-service.cmd`.
- [ ] `README.md` com build, deploy e configuracao.
- [ ] `dotnet publish` para `linux-x64` e `win-x64` sem erros.
- [ ] Todos os testes passando.

## 11. Riscos conhecidos

- **Arquivos grandes (>500MB)**: streaming mitiga consumo de memoria, mas disco lento + rede lenta pode estourar timeout do cliente. `MaxFileSizeMB` configuravel cobre o caso inicial; se virar problema, avaliar chunked upload.
- **Clock skew entre servidores**: o nome do arquivo usa timestamp do servidor da API, nao do cliente. Dois arquivos com mesmo nome sao improvaveis (uuid8 no sufixo), mas se preciso de ordenacao confiavel por envio, usar `id_recebimento`.
- **Destino em compartilhamento de rede**: latencia de gravacao pode aumentar significativamente. Recomenda-se monitorar tempo de resposta; se degradar, considerar buffer local + sync assincrono (fora do escopo v1).
- **Token unico**: rotacao exige restart. Se isso virar incomodo, evoluir para multi-token com reload via `IOptionsMonitor` (feature incremental, nao v1).
- **Sem DB**: nao ha consulta historica dentro da API. Se virar requisito, adicionar SQLite com esquema minimo (`id`, `recebido_em`, `destino`, `nome_arquivo`, `tamanho`, `ip`) sem mudar o contrato.
