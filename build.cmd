@echo off
:: Compila cli.exe y server.exe con .NET 8 (dotnet build)
setlocal
cd /d "%~dp0"

where dotnet >nul 2>nul
if errorlevel 1 (
  echo [ERROR] No se encontro .NET 8 SDK en este equipo.
  echo.
  echo Instalalo desde:
  echo   https://dotnet.microsoft.com/download/dotnet/8.0
  echo.
  pause
  exit /b 1
)

echo Compilando cliente (cli.exe) ...
dotnet build client\P2PSync.csproj -c Release -o build\client
if errorlevel 1 goto :error

echo.
echo Compilando servidor (server.exe) ...
dotnet build server\P2PSync.csproj -c Release -o build\server
if errorlevel 1 goto :error

echo.
echo [ OK ] Compilado correctamente:
echo    build\client\cli.exe
echo    build\server\server.exe
echo.
pause
exit /b 0

:error
echo.
echo [ERROR] La compilacion fallo. Revisa los mensajes de arriba.
echo.
pause
exit /b 1
