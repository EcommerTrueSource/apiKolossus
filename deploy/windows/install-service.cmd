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
