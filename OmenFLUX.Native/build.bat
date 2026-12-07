@echo off
title OmenFLUX V2 (C# Native) - Build & Publish
echo ============================================================
echo   Building OmenFLUX V2 Native Windows Application (.NET 8)
echo ============================================================
echo.

where dotnet >nul 2>nul
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] .NET 8 SDK is not installed or not in PATH.
    echo Download it from: https://dotnet.microsoft.com/download/dotnet/8.0
    pause
    exit /b 1
)

echo [1/2] Restoring packages and compiling Release single-file EXE...
dotnet publish "%~dp0OmenFLUX.csproj" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "%~dp0publish"

if %ERRORLEVEL% NEQ 0 (
    echo.
    echo [ERROR] Build failed! Review errors above.
    pause
    exit /b 1
)

echo.
echo [2/2] Build succeeded!
echo Output executable: %~dp0publish\OmenFLUX.exe
echo.
pause
