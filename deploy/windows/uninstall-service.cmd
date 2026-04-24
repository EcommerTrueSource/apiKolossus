@echo off
set SERVICE_NAME=ApiKolossus
sc stop %SERVICE_NAME%
sc delete %SERVICE_NAME%
echo Servico %SERVICE_NAME% removido.
