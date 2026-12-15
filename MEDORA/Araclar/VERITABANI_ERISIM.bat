@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
for %%I in ("%~dp0..") do set "ROOT=%%~fI\"
if not exist "%ROOT%app\setup\MEDORA.Setup.exe" (
  echo Once KURULUM.bat calistirin.
  pause
  exit /b 1
)
"%ROOT%app\setup\MEDORA.Setup.exe" sql-access --config "%ROOT%config\medora.settings.json"
set "RC=%ERRORLEVEL%"
pause
exit /b %RC%
