@echo off
rem Publica una version nueva de la Caja (ver release.ps1). Uso: release.bat [version]
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0release.ps1" %*
pause
