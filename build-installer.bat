@echo off
setlocal
cd /d "%~dp0"

rem Builds the exe that needs the .NET 10 Desktop Runtime, then the installer around it, which installs that runtime
rem when it is missing. Needs the .NET 10 SDK and Inno Setup 6.3 or newer: https://jrsoftware.org/isdl.php

set "ISCC="
for %%V in (6 7) do for %%P in ("%ProgramFiles(x86)%\Inno Setup %%V\ISCC.exe" "%ProgramFiles%\Inno Setup %%V\ISCC.exe" "%LOCALAPPDATA%\Programs\Inno Setup %%V\ISCC.exe") do (
    if exist %%P set "ISCC=%%~P"
)
if not defined ISCC (
    echo Inno Setup 6 or 7 was not found. Install it from https://jrsoftware.org/isdl.php
    pause
    exit /b 1
)

echo --- Cleaning Old Builds ---
if exist "dist-framework" rmdir /s /q "dist-framework"
if exist "dist-installer" rmdir /s /q "dist-installer"

echo.
echo --- Building Executable ---
dotnet publish src\SMTCBridge\SMTCBridge.csproj -c Release -o dist-framework --self-contained false -p:EnableCompressionInSingleFile=false
if %errorlevel% neq 0 (
    echo.
    echo Build failed. The .NET 10 SDK or newer is needed: https://dotnet.microsoft.com/download
    pause
    exit /b 1
)

echo.
echo --- Building Installer ---
"%ISCC%" installer\SMTC-Bridge.iss
if %errorlevel% neq 0 (
    echo.
    echo The installer could not be built.
    pause
    exit /b 1
)

echo.
echo --- Build Complete! ---
echo Check the 'dist-installer' folder for the setup.
pause
