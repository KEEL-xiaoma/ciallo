@echo off
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0.."
if not exist .build mkdir .build
call "plugins\ciallo\scripts\build.cmd" ".build\Ciallo.exe"
if errorlevel 1 goto failed
set "fx=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%fx%\csc.exe" set "fx=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
set "src=plugins\ciallo\src"
"%fx%\csc.exe" /nologo /warnaserror /codepage:65001 /r:System.Web.Extensions.dll /out:.build\UsageTests.exe %src%\Usage.cs %src%\Sessions.cs %src%\Route.cs tests\UsageTests.cs
if errorlevel 1 goto failed
.build\UsageTests.exe
if errorlevel 1 goto failed
"%fx%\csc.exe" /nologo /warnaserror /codepage:65001 /r:System.Web.Extensions.dll /out:.build\SwitchTests.exe %src%\Usage.cs %src%\Sessions.cs %src%\Route.cs tests\SwitchTests.cs
if errorlevel 1 goto failed
.build\SwitchTests.exe
if errorlevel 1 goto failed
"%fx%\csc.exe" /nologo /warnaserror /codepage:65001 /r:System.Web.Extensions.dll /r:System.Drawing.dll /out:.build\RenderTests.exe %src%\Usage.cs %src%\Sessions.cs %src%\Route.cs %src%\View.cs tests\RenderTests.cs
if errorlevel 1 goto failed
.build\RenderTests.exe .build
if errorlevel 1 goto failed
popd
exit /b 0
:failed
popd
exit /b 1
