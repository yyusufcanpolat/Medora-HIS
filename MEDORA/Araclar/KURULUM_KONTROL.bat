@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
for %%I in ("%~dp0..") do set "ROOT=%%~fI\"
set "CFG=%ROOT%config\medora.settings.json"
set "LOG=%ROOT%logs\KURULUM_KONTROL.log"
if not exist "%ROOT%logs" mkdir "%ROOT%logs"
echo ==== %date% %time% ==== > "%LOG%"
where dotnet >nul 2>&1
if errorlevel 1 goto sdkerror
dotnet --list-sdks | findstr /r /c:"^8\." /c:"^9\." /c:"^1[0-9]\." >nul
if errorlevel 1 goto sdkerror
if not exist "%CFG%" goto cfgerror
echo [1/2] .NET SDK mevcut. LocalDB 2022 / 2025 denetleniyor...
dotnet run --project "%ROOT%src\MEDORA.Setup\MEDORA.Setup.csproj" -c Release -- check --config "%CFG%" >> "%LOG%" 2>&1
set "RC=%ERRORLEVEL%"
type "%LOG%"
if not "%RC%"=="0" goto error
echo [2/2] Ortam hazir.
exit /b 0
:sdkerror
set "RC=10"
echo [HATA] .NET 8 veya daha yeni SDK gerekli. >> "%LOG%"
goto error
:cfgerror
set "RC=12"
echo [HATA] Ayar dosyasi yok. >> "%LOG%"
:error
echo [HATA] On kontrol basarisiz. Log: "%LOG%"
type "%LOG%"
echo SQL Server 2022 (16.x) veya 2025 (17.x) Express LocalDB ve .NET SDK kurulumunu kontrol edin.
pause
exit /b %RC%
