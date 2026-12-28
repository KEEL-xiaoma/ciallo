@echo off
setlocal EnableExtensions DisableDelayedExpansion
if not defined LOCALAPPDATA exit /b 1
set "data=%LOCALAPPDATA%\Ciallo"
if not exist "%data%" mkdir "%data%"
(echo paused)>"%data%\paused"
if errorlevel 1 exit /b 1
if exist "%data%\Ciallo-1.1.2.exe" (
  "%data%\Ciallo-1.1.2.exe" --quit
) else if exist "%data%\Ciallo-1.1.1.exe" (
  "%data%\Ciallo-1.1.1.exe" --quit
) else if exist "%data%\Ciallo-1.1.0.exe" (
  "%data%\Ciallo-1.1.0.exe" --quit
) else if exist "%data%\Ciallo-1.0.0.exe" (
  "%data%\Ciallo-1.0.0.exe" --quit
)
echo Ciallo stopped. Its hook will stay paused until you run Start.cmd.
echo Plugin files, settings and session history have been kept.
