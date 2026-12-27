@echo off
rem Builds the mod and its release zip. Run "build.cmd -Check" to also check both against the game's assemblies.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" %*
exit /b %ERRORLEVEL%
