@echo off
setlocal
set "EXE=%~dp0ConversorFilmes.App\bin\Release\net8.0-windows\ConversorFilmes.exe"

if not exist "%EXE%" (
    echo Compilando Conversor de Filmes pela primeira vez...
    dotnet build "%~dp0ConversorFilmes.App\ConversorFilmes.App.csproj" -c Release
    if errorlevel 1 (
        echo.
        echo Erro ao compilar. Verifique se o .NET 8 SDK esta instalado.
        pause
        exit /b 1
    )
)

start "" "%EXE%"
endlocal
