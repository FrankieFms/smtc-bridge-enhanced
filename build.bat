@echo off
setlocal
cd /d "%~dp0"

echo --- Cleaning Old Builds ---
if exist "dist" rmdir /s /q "dist"

echo.
echo --- Building Executable ---
dotnet publish src\SMTCBridge\SMTCBridge.csproj -c Release -o dist
if %errorlevel% neq 0 (
    echo.
    echo Build failed. The .NET 10 SDK or newer is needed: https://dotnet.microsoft.com/download
    pause
    exit /b 1
)

echo.
echo --- Build Complete! ---
echo Check the 'dist' folder for SMTC-Bridge.exe.
pause
