@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
set "ROOT=%~dp0"
set "CFG=%ROOT%config\medora.settings.json"
set "EXE=%ROOT%app\web\MEDORA.Web.exe"
if not exist "%ROOT%app\.kurulum_tamam" goto install
if not exist "%EXE%" goto install
if not exist "%ROOT%Database\medoraDB.mdf" goto install
if not exist "%ROOT%Database\medoraDB_log.ldf" goto install
goto launch
:install
call "%ROOT%KURULUM.bat" --auto
if errorlevel 1 exit /b 1
:launch
pushd "%ROOT%app\web"
echo Web sitesi: http://127.0.0.1:5080/
echo Web hizmetini kapatmak icin Ctrl+C kullanin.
"%EXE%" --config "%CFG%"
set "RC=%ERRORLEVEL%"
popd
if not "%RC%"=="0" pause
exit /b %RC%
:missing
echo [HATA] Once KURULUM.bat calistirin.
pause
exit /b 1
