@echo off
rem Builds, checks and publishes the mod as a GitHub release. See release.ps1 for what it needs.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0release.ps1" %*
exit /b %ERRORLEVEL%
