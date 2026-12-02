@echo off
setlocal
cd /d "%~dp0"

echo [1/2] Compilando Nevada.exe (incluye .NET, no hace falta instalarlo en otras PCs)...
dotnet publish Nevada.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true -o publicado
if errorlevel 1 goto :error

set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not exist "%ISCC%" set "ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"
if not exist "%ISCC%" set "ISCC=%LocalAppData%\Programs\Inno Setup 6\ISCC.exe"
if not exist "%ISCC%" (
  echo.
  echo No encontre Inno Setup 6. Instalalo con:
  echo     winget install JRSoftware.InnoSetup
  echo y vuelve a ejecutar este archivo.
  goto :fin
)

echo [2/2] Creando el instalador...
"%ISCC%" instalador\Nevada.iss
if errorlevel 1 goto :error

echo.
echo Listo: el instalador esta en instalador\salida\
explorer "instalador\salida"
goto :fin

:error
echo.
echo Algo fallo. Revisa los mensajes de arriba.
:fin
pause
