@echo off
rem MEDORA - Masaustu uygulamasini baslatir; ilk acilista kurulumu yapar.
setlocal EnableExtensions DisableDelayedExpansion
set "ROOT=%~dp0"
set "CFG=%ROOT%config\medora.settings.json"
set "EXE=%ROOT%app\desktop\MEDORA.Desktop.exe"
if not exist "%ROOT%app\.kurulum_tamam" goto install
if not exist "%EXE%" goto install
if not exist "%ROOT%Database\medoraDB.mdf" goto install
if not exist "%ROOT%Database\medoraDB_log.ldf" goto install
goto launch
:install
call "%ROOT%KURULUM.bat" --auto
if errorlevel 1 exit /b 1
:launch
start "" "%EXE%" --config "%CFG%"
exit /b 0
