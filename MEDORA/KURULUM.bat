@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
set "ROOT=%~dp0"
set "CFG=%ROOT%config\medora.settings.json"
set "LOG=%ROOT%logs\KURULUM.log"
if not exist "%ROOT%logs" mkdir "%ROOT%logs"
echo ==== %date% %time% ==== > "%LOG%"
if exist "%ROOT%app\.kurulum_tamam" del "%ROOT%app\.kurulum_tamam"
echo MEDORA - medoraDB yerel kurulum
call "%ROOT%Araclar\KURULUM_KONTROL.bat"
if errorlevel 1 goto failed
echo [1/4] Masaustu derleniyor...
dotnet publish "%ROOT%src\MEDORA.Desktop\MEDORA.Desktop.csproj" -c Release -o "%ROOT%app\desktop" >> "%LOG%" 2>&1
if errorlevel 1 goto failed
echo [2/4] Web derleniyor...
dotnet publish "%ROOT%src\MEDORA.Web\MEDORA.Web.csproj" -c Release -o "%ROOT%app\web" >> "%LOG%" 2>&1
if errorlevel 1 goto failed
echo [3/4] Kurulum araci derleniyor...
dotnet publish "%ROOT%src\MEDORA.Setup\MEDORA.Setup.csproj" -c Release -o "%ROOT%app\setup" >> "%LOG%" 2>&1
if errorlevel 1 goto failed
echo [4/4] Veritabani ve baslangic verisi hazirlaniyor...
rem Parolalari icerebilecek kurulum ciktisi gunluge yazilmaz.
"%ROOT%app\setup\MEDORA.Setup.exe" install --training --classroom-accounts --config "%CFG%"
set "RC=%ERRORLEVEL%"
echo Veritabani kurulum cikis kodu: %RC% >> "%LOG%"
if "%RC%"=="10" goto done
if not "%RC%"=="0" goto failed
:done
> "%ROOT%app\.kurulum_tamam" echo MEDORA
if /I "%~1"=="--auto" exit /b 0
echo.
echo Kurulum tamamlandi. Mevcut parolalar otomatik degistirilmez.
echo Masaustu: BASLAT.bat
echo Web: WEB_BASLAT.bat
echo Veritabani: Database\medoraDB.mdf ve medoraDB_log.ldf
echo Kullanici listesi: data\private\KULLANICILAR.txt
echo SSMS icin parola ile salt okunur erisim olusturmak ister misiniz?
choice /C EH /N /M "E: Evet, H: Hayir [E/H] "
if errorlevel 2 goto skip_sql_access
call "%ROOT%Araclar\VERITABANI_ERISIM.bat"
if errorlevel 1 echo [UYARI] SSMS parola erisimi olusturulamadi; uygulama kurulumu tamamlandi.
:skip_sql_access
if exist "%ROOT%data\private\KULLANICILAR.txt" start "" notepad.exe "%ROOT%data\private\KULLANICILAR.txt"
pause
exit /b 0
:failed
echo.
echo [HATA] Kurulum tamamlanamadi. Yukaridaki hata ile log dosyalarini kontrol edin.
type "%LOG%"
echo Derleme: "%LOG%"
echo On kontrol: "%ROOT%logs\KURULUM_KONTROL.log"
pause
exit /b 1
