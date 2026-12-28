@echo off
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0.."
if not exist .build mkdir .build
set "run=.build\runs\%RANDOM%-%RANDOM%-%RANDOM%"
mkdir "%run%"
if errorlevel 1 goto failed
echo Keeping fixtures and renders in %run%
call "plugins\ciallo\scripts\build.cmd" "%run%\Ciallo.exe"
if errorlevel 1 goto failed
set "fx=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%fx%\csc.exe" set "fx=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
set "src=plugins\ciallo\src"
set "core=%src%\Usage.cs %src%\Sessions.cs %src%\Route.cs %src%\Names.cs"
"%fx%\csc.exe" /nologo /warnaserror /codepage:65001 /r:System.Web.Extensions.dll /out:%run%\UsageTests.exe %core% tests\UsageTests.cs
if errorlevel 1 goto failed
"%run%\UsageTests.exe"
if errorlevel 1 goto failed
"%fx%\csc.exe" /nologo /warnaserror /codepage:65001 /r:System.Web.Extensions.dll /out:%run%\SwitchTests.exe %core% tests\SwitchTests.cs
if errorlevel 1 goto failed
"%run%\SwitchTests.exe"
if errorlevel 1 goto failed
"%fx%\csc.exe" /nologo /warnaserror /codepage:65001 /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:"%fx%\WPF\WindowsBase.dll" /r:"%fx%\WPF\UIAutomationClient.dll" /r:"%fx%\WPF\UIAutomationTypes.dll" /main:TitleTests /out:%run%\TitleTests.exe %src%\*.cs tests\TitleTests.cs
if errorlevel 1 goto failed
"%run%\TitleTests.exe"
if errorlevel 1 goto failed
"%fx%\csc.exe" /nologo /warnaserror /codepage:65001 /r:System.Web.Extensions.dll /r:System.Drawing.dll /out:%run%\RenderTests.exe %core% %src%\View.cs tests\RenderTests.cs
if errorlevel 1 goto failed
"%run%\RenderTests.exe" "%run%"
if errorlevel 1 goto failed
call tests\hook.cmd "%CD%\%run%"
if errorlevel 1 goto failed
copy /Y "%run%\Ciallo.exe" ".build\Ciallo.exe" >nul
if errorlevel 1 goto failed
popd
exit /b 0
:failed
popd
exit /b 1
