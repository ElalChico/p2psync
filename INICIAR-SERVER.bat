@echo off
setlocal
title P2PSync - Iniciando Servidor
cd /d "%~dp0"

set "DLL=%~dp0server.dll"
if not exist "%DLL%" (
  echo [ERROR] No se encuentra server.dll en:
  echo   %DLL%
  echo.
  echo Solucion: verifica que server.dll este en la misma carpeta que este .bat.
  echo.
  pause
  exit /b 1
)

set "DOTNET=dotnet"
where dotnet >nul 2>nul
if errorlevel 1 (
  if exist "C:\Program Files\dotnet\dotnet.exe" (
    set "DOTNET=C:\Program Files\dotnet\dotnet.exe"
  ) else (
    echo [AVISO] No se encontro .NET en este equipo.
    echo P2PSync lo necesita para funcionar.
    echo.
    echo Se va a instalar automaticamente el .NET 8 oficial
    echo descargado de Microsoft.
    echo.
    call "%~dp0INSTALAR-DOTNET.bat"
    rem Reintentar despues de instalar
    set "DOTNET=dotnet"
    where dotnet >nul 2>nul
    if errorlevel 1 (
      if exist "C:\Program Files\dotnet\dotnet.exe" (
        set "DOTNET=C:\Program Files\dotnet\dotnet.exe"
      ) else (
        echo [ERROR] .NET sigue sin estar disponible.
        echo Instala manualmente desde:
        echo   https://dotnet.microsoft.com/download/dotnet/8.0
        echo.
        pause
        exit /b 1
      )
    )
  )
)

echo Iniciando servidor P2PSync...
echo DLL: %DLL%
echo DOTNET: %DOTNET%
echo.

rem "start" lanza el proceso DESLIGADO de esta ventana.
rem Al cerrar esta ventana, el servidor SIGUE corriendo.
start "P2PSync Server" /D "%~dp0" "%DOTNET%" "%DLL%"
if errorlevel 1 (
  echo [ERROR] No se pudo iniciar el servidor.
  echo.
  echo Si ves un mensaje de Windows Defender / Seguridad, revisa:
  echo   Seguridad de Windows ^> Proteccion contra virus y amenazas ^> Historial de proteccion
  echo y permite/restaura lo bloqueado de esta carpeta.
  echo.
  pause
  exit /b 1
)

echo [OK] Servidor iniciado en segundo plano.
echo Puedes cerrar esta ventana: el servidor SEGUIRA abierto.
echo.
echo [Si el servidor no aparece, revisa server-error.log en esta carpeta
echo  o el Historial de proteccion de Windows Defender.]
echo.
pause
endlocal
