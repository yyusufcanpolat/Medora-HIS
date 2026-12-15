@echo off
rem MEDORA - Zamanlanmis otomatik yedek gorevini Windows Gorev Zamanlayici'ya ekler veya kaldirir.
rem Once masaustunde Sistem > Yedekler > "Otomatik yedegi ac" ile araligi ve yedek parolasini olusturun.
rem Kullanim: ZAMANLI_YEDEK.bat        (gorevi saatlik kontrol olarak ekler)
rem           ZAMANLI_YEDEK.bat kaldir (gorevi siler)
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
for %%I in ("%~dp0..") do set "ROOT=%%~fI\"
set "CFG=%ROOT%config\medora.settings.json"
set "EXE=%ROOT%app\setup\MEDORA.Setup.exe"
set "TASK=MEDORA Otomatik Yedek"
if not exist "%ROOT%logs" mkdir "%ROOT%logs"
if /i "%~1"=="kaldir" (
  schtasks /Delete /TN "%TASK%" /F
  exit /b %ERRORLEVEL%
)
if not exist "%EXE%" ( echo [HATA] Once KURULUM.bat calistirin. & exit /b 1 )
rem Gorev her saat calisir; yedek yalnizca ayarlanan aralik doldugunda alinir.
schtasks /Create /TN "%TASK%" /SC HOURLY /F /TR "\"%EXE%\" autobackup --config \"%CFG%\""
set "RC=%ERRORLEVEL%"
echo %date% %time% zamanli yedek gorevi kurulum kodu %RC% >> "%ROOT%logs\ZAMANLI_YEDEK.log"
if not "%RC%"=="0" ( echo [HATA] Gorev eklenemedi ^(kod %RC%^). & exit /b %RC% )
echo Gorev eklendi: "%TASK%". Web sunucusu acikken de otomatik yedek kontrolu yapilir.
exit /b 0
