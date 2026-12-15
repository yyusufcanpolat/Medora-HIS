@echo off
rem MEDORA - xUnit testleri. Testler YALNIZ MEDORA_Test adli ayri bir veritabaninda calisir (her kosuda yeniden kurulur).
rem Kurulu MEDORA veritabani hicbir zaman test hedefi olmaz.
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
for %%I in ("%~dp0..") do set "ROOT=%%~fI\"
set "LOG=%ROOT%logs\TEST.log"
if not exist "%ROOT%logs" mkdir "%ROOT%logs"
if not exist "%ROOT%logs\TestResults" mkdir "%ROOT%logs\TestResults"
echo ==== %date% %time% ==== >> "%LOG%"
set "MEDORA_SETTINGS=%ROOT%config\medora.settings.json"
set "MEDORA_TEST_DATABASE="
set "MEDORA_SEEDED_DATABASE="
set "MEDORA_SEEDED_DATA_DIR="
echo [BILGI] Testler yeni benzersiz MEDORA_Test veritabaninda calisir. Egitim kabul testleri atlanir.
dotnet test "%ROOT%tests\MEDORA.Tests\MEDORA.Tests.csproj" -c Release --logger "trx;LogFileName=MEDORA_Testleri.trx" --results-directory "%ROOT%logs\TestResults" >> "%LOG%" 2>&1
set "RC=%ERRORLEVEL%"
findstr /r /c:"Passed!" /c:"Failed!" /c:"Total tests" /c:"Passed:" /c:"Failed:" "%LOG%"
if not "%RC%"=="0" ( echo [HATA] Basarisiz test var. Ayrinti: "%LOG%" & exit /b %RC% )
echo Calistirilan testler gecti; atlanan testler TRX dosyasinda belirtilir. Sonuc dosyasi: logs\TestResults\MEDORA_Testleri.trx
exit /b 0
