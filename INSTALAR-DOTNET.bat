@echo off
setlocal
title P2PSync - Instalar .NET 8 (SDK + Desktop Runtime)
color 0B

echo.
echo  =====================================================
echo   INSTALADOR DE .NET 8 para P2PSync
echo  =====================================================
echo.
echo  P2PSync necesita el runtime de .NET 8 para funcionar.
echo  Este instalador descarga el instalador OFICIAL de
echo  Microsoft (dotnet.microsoft.com) y lo ejecuta.
echo.
echo  Se instalara: .NET 8 SDK (incluye Desktop Runtime
echo  para WinForms/Windows, que es lo que usa P2PSync).
echo.

rem ---------- 1) ¿Ya esta instalado? ----------
where dotnet >nul 2>nul
if not errorlevel 1 (
    for /f "tokens=*" %%v in ('dotnet --version 2^>nul') do set "VER=%%v"
    if defined VER (
        echo  [OK] .NET ya esta instalado. Version: %VER%
        echo  No hace falta instalar nada.
        echo.
        pause
        exit /b 0
    )
)
if exist "C:\Program Files\dotnet\dotnet.exe" (
    "C:\Program Files\dotnet\dotnet.exe" --version >nul 2>nul
    if not errorlevel 1 (
        echo  [OK] .NET ya esta instalado en C:\Program Files\dotnet
        echo  No hace falta instalar nada.
        echo.
        pause
        exit /b 0
    )
)

echo  No se encontro .NET en este equipo.
echo.
set /p CONF=  ¿Quieres instalarlo ahora? (S/N): 
if /i not "%CONF%"=="S" (
    echo  Instalacion cancelada por el usuario.
    echo.
    pause
    exit /b 0
)

rem ---------- 2) Intentar con winget (oficial) ----------
where winget >nul 2>nul
if not errorlevel 1 (
    echo.
    echo  Instalando .NET 8 SDK con winget... (puede tardar unos minutos)
    winget install --id Microsoft.DotNet.SDK.8 -e --accept-package-agreements --accept-source-agreements --silent
    if not errorlevel 1 goto :verificar
    echo  [AVISO] winget fallo, se usara el instalador oficial directamente.
)

rem ---------- 3) Descargar instalador oficial con curl ----------
set "URL=https://aka.ms/dotnet/8.0/dotnet-sdk-win-x64.exe"
set "EXE=%TEMP%\dotnet-sdk-win-x64.exe"

echo.
echo  Descargando instalador oficial de Microsoft...
echo  URL: %URL%
echo  Destino: %EXE%
echo.

curl -L -o "%EXE%" "%URL%"
if errorlevel 1 (
    echo  [ERROR] No se pudo descargar con curl.
    echo  Prueba a descargarlo manualmente desde:
    echo    https://dotnet.microsoft.com/download/dotnet/8.0
    echo  y ejecutalo (elige SDK x64).
    echo.
    pause
    exit /b 1
)

if not exist "%EXE%" (
    echo  [ERROR] El archivo descargado no existe.
    pause
    exit /b 1
)

rem ---------- 4) Ejecutar instalador oficial ----------
echo.
echo  Ejecutando instalador oficial de .NET 8...
echo  (puede pedir confirmacion de UAC: acepta)
echo.
"%EXE%" /install /quiet /norestart
set "RC=%errorlevel%"

echo.
if "%RC%"=="0" (
    echo  [OK] Instalacion completada.
) else if "%RC%"=="1641" (
    echo  [OK] Instalacion completada (se requiere reinicio).
) else if "%RC%"=="3010" (
    echo  [OK] Instalacion completada (se requiere reinicio para terminar).
) else (
    echo  [AVISO] El instalador devolvio codigo %RC%.
    echo  Si no funciona, ejecuta el instalador manualmente:
    echo    %EXE%
    echo  O descargalo de https://dotnet.microsoft.com/download/dotnet/8.0
)

del "%EXE%" >nul 2>nul

:verificar
rem ---------- 5) Verificar ----------
set "PATH=%PATH%;C:\Program Files\dotnet"
echo.
if exist "C:\Program Files\dotnet\dotnet.exe" (
    echo  Verificando instalacion...
    "C:\Program Files\dotnet\dotnet.exe" --version
    echo.
    echo  [OK] .NET 8 instalado correctamente.
    echo  Ya puedes usar INICIAR-SERVER.bat e INICIAR-CLI.bat
) else (
    echo  [ERROR] No se encontro dotnet.exe despues de instalar.
    echo  Reinicia el equipo e intentalo de nuevo, o instala manualmente:
    echo    https://dotnet.microsoft.com/download/dotnet/8.0
)

echo.
pause
endlocal
