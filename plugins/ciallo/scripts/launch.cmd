@echo off
setlocal EnableExtensions DisableDelayedExpansion
if not defined LOCALAPPDATA exit /b 1
set "data=%LOCALAPPDATA%\Ciallo"
set "exe=%data%\Ciallo-1.0.0.exe"
if /i "%~1"=="--hook" if exist "%data%\paused" exit /b 0
if not exist "%data%" mkdir "%data%"
if not exist "%exe%" (
  call "%~dp0build.cmd" "%exe%" >nul
  if errorlevel 1 goto failed
)
if /i "%~1"=="--hook" (
  "%exe%" --hook
  exit /b 0
)
start "" "%exe%" --show
exit /b 0
:failed
if /i "%~1"=="--hook" exit /b 0
echo Ciallo could not compile. Run scripts\build.cmd with an output path to see the compiler error.
exit /b 1
