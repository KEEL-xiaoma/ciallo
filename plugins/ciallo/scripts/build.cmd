@echo off
setlocal EnableExtensions DisableDelayedExpansion
if "%~1"=="" exit /b 2
set "fx=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%fx%\csc.exe" set "fx=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%fx%\csc.exe" (
  echo Missing .NET Framework 4.8 C# compiler.
  exit /b 1
)
set "src=%~dp0..\src"
"%fx%\csc.exe" /nologo /codepage:65001 /optimize+ /target:winexe /platform:anycpu /out:"%~f1" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:"%fx%\WPF\WindowsBase.dll" /r:"%fx%\WPF\UIAutomationClient.dll" /r:"%fx%\WPF\UIAutomationTypes.dll" "%src%\App.cs" "%src%\Names.cs" "%src%\Route.cs" "%src%\Sessions.cs" "%src%\Usage.cs" "%src%\View.cs" "%src%\Windows.cs"
exit /b %errorlevel%
