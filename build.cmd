@echo off
:: Compila server.exe y cli.exe con csc (.NET Framework incluido en Windows)
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo [ERROR] No se encontro csc.exe ^(.NET Framework 4^)
  pause
  exit /b 1
)
echo Compilando server.exe ...
"%CSC%" /nologo /target:winexe /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:server.exe src\common.cs src\server.cs
if errorlevel 1 goto :error
echo Compilando cli.exe ...
"%CSC%" /nologo /target:winexe /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:cli.exe src\common.cs src\cli.cs
if errorlevel 1 goto :error
echo.
echo [ OK ] Compilado: server.exe y cli.exe
pause
exit /b 0
:error
echo [ERROR] La compilacion fallo.
pause
exit /b 1
