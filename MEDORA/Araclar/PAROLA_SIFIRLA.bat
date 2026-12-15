@echo off
rem MEDORA - Parola sifirlama (yerel kurtarma): yeni gecici parolalar uretir, kilitleri acar,
rem ilk giriste parola degisimini zorunlu kilar ve data\private\KULLANICILAR.txt + Excel listesini
rem veritabaniyla birebir ayni olacak sekilde yeniden yazar. Eski listeler data\private\eski\ altina tasinir.
rem Kullanim: PAROLA_SIFIRLA.bat            (tum personel + Super Yonetici)
rem           PAROLA_SIFIRLA.bat yonetici   (yalniz Super Yonetici yusuf.polat)
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
for %%I in ("%~dp0..") do set "ROOT=%%~fI\"
set "CFG=%ROOT%config\medora.settings.json"
set "LOG=%ROOT%logs\PAROLA_SIFIRLA.log"
if not exist "%ROOT%logs" mkdir "%ROOT%logs"
echo ==== %date% %time% ==== >> "%LOG%"
set "MODE="
if /i "%~1"=="yonetici" set "MODE=--admin-only"

echo DIKKAT: Secilen hesaplarin mevcut parolalari degisecektir.
choice /C EH /M "Devam edilsin mi (E=Evet, H=Hayir)"
if errorlevel 2 exit /b 0

echo Kurulum araci hazirlaniyor...
dotnet publish "%ROOT%src\MEDORA.Setup\MEDORA.Setup.csproj" -c Release -o "%ROOT%app\setup" >> "%LOG%" 2>&1
if errorlevel 1 ( echo [HATA] Kurulum araci derlenemedi. Ayrinti: "%LOG%" & pause & exit /b 22 )

echo Parolalar yenileniyor (tum hesaplar icin 1-2 dakika surebilir)...
"%ROOT%app\setup\MEDORA.Setup.exe" reset-passwords %MODE% --config "%CFG%"
set "RC=%ERRORLEVEL%"
echo reset-passwords cikis kodu %RC% >> "%LOG%"
if not "%RC%"=="0" ( echo [HATA] Parolalar sifirlanamadi ^(kod %RC%^). & pause & exit /b %RC% )
if exist "%ROOT%data\private\KULLANICILAR.txt" start "" notepad.exe "%ROOT%data\private\KULLANICILAR.txt"
pause
exit /b 0
