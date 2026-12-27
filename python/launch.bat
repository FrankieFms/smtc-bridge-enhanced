@echo off
rem The script looks for smtc-bridge.ico in the current folder, which has to be the repository root.
cd /d "%~dp0.."
python python\smtc-bridge.pyw
