@echo off
setlocal EnableExtensions DisableDelayedExpansion
if "%~1"=="" exit /b 2
set "LOCALAPPDATA=%~f1\hook-fixture"
set "app=%LOCALAPPDATA%\Ciallo"
set "exe=%app%\Ciallo-1.1.2.exe"
mkdir "%app%"
if errorlevel 1 exit /b 1
rem The tray writes a mark with no newline. The stop script writes CRLF.
(<nul set /p "=paused")>"%app%\paused"
call "%~dp0..\plugins\ciallo\scripts\launch.cmd" --hook <nul
if exist "%exe%" exit /b 1
(echo paused)>"%app%\paused"
call "%~dp0..\plugins\ciallo\scripts\launch.cmd" --hook <nul
if exist "%exe%" exit /b 1
rem An empty submission cannot start a window, but does exercise compilation.
(<nul set /p "=resumed")>"%app%\paused"
call "%~dp0..\plugins\ciallo\scripts\launch.cmd" --hook <nul
if not exist "%exe%" exit /b 1
echo 3 pause and resume launcher checks passed.
exit /b 0
