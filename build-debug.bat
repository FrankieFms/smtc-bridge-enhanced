@echo off
setlocal
cd /d "%~dp0"

rem A debug build logs every request (with its headers and the answer) and what the media sessions hold,
rem in logs\smtc-bridge.log, and keeps the latest JSON in logs\last-payload.json. Widgets see the same app_version.
rem It needs the .NET 10 Desktop Runtime. For one that runs without it, remove the two options after DebugLog=true.

echo --- Cleaning Old Debug Builds ---
if exist "dist-debug" rmdir /s /q "dist-debug"

echo.
echo --- Building Debug Executable ---
dotnet publish src\SMTCBridge\SMTCBridge.csproj -c Release -o dist-debug -p:DebugLog=true --self-contained false -p:EnableCompressionInSingleFile=false
if %errorlevel% neq 0 (
    echo.
    echo Build failed. The .NET 10 SDK or newer is needed: https://dotnet.microsoft.com/download
    pause
    exit /b 1
)

echo.
echo --- Build Complete! ---
echo Check the 'dist-debug' folder for SMTC-Bridge.exe.
pause
