@echo off
rem Copies the built mod into the game's Mods folder. Run build.cmd first.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" %*
exit /b %ERRORLEVEL%
