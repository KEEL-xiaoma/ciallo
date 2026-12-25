@echo off
setlocal EnableExtensions DisableDelayedExpansion
if not defined LOCALAPPDATA exit /b 1
set "data=%LOCALAPPDATA%\Ciallo"
if exist "%data%\Ciallo-1.0.0.exe" "%data%\Ciallo-1.0.0.exe" --quit
where codex.exe >nul 2>&1
if not errorlevel 1 (
  codex.exe plugin remove ciallo@ciallo-local
  codex.exe plugin marketplace remove ciallo-local
)
if exist "%data%\Ciallo-1.0.0.exe" del /q "%data%\Ciallo-1.0.0.exe"
if exist "%data%\layout.txt" del /q "%data%\layout.txt"
if exist "%data%\session.id" del /q "%data%\session.id"
if exist "%data%\paused" del /q "%data%\paused"
if exist "%data%\Ciallo-1.0.0.exe" (
  echo Ciallo is still running. Close it from the tray, then retry.
  exit /b 1
)
echo Ciallo removed. No Codex sessions were modified.
