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

```json
{ "status": "ok", "versao": "1.0.0", "destinos": { "PROD": "ok" } }
```

## Testes

```bash
dotnet test
```

## Reverse proxy recomendado

Em producao, coloque Nginx ou IIS na frente do Kestrel para TLS e rate limiting.
No Nginx, lembre-se de ajustar `client_max_body_size` para combinar com
`MaxFileSizeMB`.
