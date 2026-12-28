@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
node "%~dp0usage.mjs" stop
set "rc=%errorlevel%"
if /i not "%~1"=="--quiet" pause
exit /b %rc%
