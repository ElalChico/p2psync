@echo off
setlocal
title P2PSync - Iniciando Servidor
cd /d "%~dp0"

set "EXE=%~dp0server.exe"
set "DLL=%~dp0server.dll"
if not exist "%EXE%" if not exist "%DLL%" (
  echo [ERROR] No se encuentra server.exe ni server.dll en:
  echo   %~dp0
  echo.
  pause
  exit /b 1
)

echo Iniciando servidor P2PSync...
echo.

rem --- 1) Intento con el ejecutable (sin ventana de consola) ---
if exist "%EXE%" (
  start "" /D "%~dp0" "%EXE%"
  ping -n 3 127.0.0.1 >nul
  tasklist /FI "IMAGENAME eq server.exe" /NH 2>nul | findstr /I "server.exe" >nul
  if not errorlevel 1 goto :ok
  echo [AVISO] server.exe no quedo corriendo; probando con dotnet...
)

rem --- 2) Alternativa: dotnet sobre el dll (consola minimizada) ---
if exist "%DLL%" (
  set "DOTNET=dotnet"
  where dotnet >nul 2>nul
  if errorlevel 1 (
    if exist "C:\Program Files\dotnet\dotnet.exe" set "DOTNET=C:\Program Files\dotnet\dotnet.exe"
  )
  start "P2PSync Server" /MIN /D "%~dp0" "%DOTNET%" "%DLL%"
  ping -n 3 127.0.0.1 >nul
  goto :ok
)

echo [ERROR] No se pudo iniciar el servidor.
echo.
pause
exit /b 1

:ok
echo.
echo [OK] Servidor iniciado en segundo plano.
echo Puedes cerrar esta ventana: el servidor SEGUIRA abierto.
echo.
echo Si no aparece la ventana del servidor, revisa:
echo   - Seguridad de Windows ^> Historial de proteccion
echo   - server-error.log en esta carpeta
echo.
pause
endlocal
