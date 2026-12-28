@echo off
rem A manual preview must show this build even if a previous version is running.
call "%~dp0plugins\ciallo\scripts\launch.cmd" --upgrade
if errorlevel 1 pause
