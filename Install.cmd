@echo off
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0"
if not defined LOCALAPPDATA goto failed
where codex.exe >nul 2>&1
if errorlevel 1 goto nocli
set "data=%LOCALAPPDATA%\Ciallo"
if not exist "%data%" mkdir "%data%"
if not exist "%data%\Ciallo-1.1.0.exe" (
  call "plugins\ciallo\scripts\build.cmd" "%data%\Ciallo-1.1.0.exe"
  if errorlevel 1 goto failed
)
codex.exe plugin marketplace add .
if errorlevel 1 goto failed
codex.exe plugin add ciallo@ciallo-local
if errorlevel 1 goto failed
call "plugins\ciallo\scripts\launch.cmd" --upgrade
if errorlevel 1 goto failed
echo Ciallo is ready. Bring Codex to the foreground. Right-click for settings.
popd
exit /b 0
:nocli
echo Codex CLI is not on PATH. Launching Ciallo in standalone mode.
call "plugins\ciallo\scripts\launch.cmd" --upgrade
if errorlevel 1 goto failed
popd
exit /b 0
:failed
echo Install failed. See README.md for standalone use.
popd
if /i not "%~1"=="--quiet" pause
exit /b 1
