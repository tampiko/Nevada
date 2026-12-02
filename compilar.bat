@echo off
REM Genera un solo Nevada.exe en la carpeta "publicado" (requiere el .NET 8 SDK).
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publicado
if %errorlevel%==0 (
  echo.
  echo Listo: publicado\Nevada.exe
)
pause
