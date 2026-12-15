@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
for %%I in ("%~dp0..") do set "ROOT=%%~fI\"
set "CFG=%ROOT%config\medora.settings.json"
set "EXE=%ROOT%app\setup\MEDORA.Setup.exe"
echo MEDORA masaustu, web ve SSMS baglantilarini kapatin.
if not exist "%EXE%" goto missing
choice /C EH /M "Tum baglantilari kapattiniz mi (E=Evet, H=Hayir)"
if errorlevel 2 exit /b 1
"%EXE%" detach --config "%CFG%"
if errorlevel 1 goto failed
echo Database ve data dahil tum klasoru tasiyabilirsiniz.
echo Tasidiktan sonra BASLAT.bat ile acin. Yeniden kurulum zorunlu degil.
pause
exit /b 0
:missing
echo [HATA] Once KURULUM.bat calistirin.
goto failed
:failed
echo [HATA] Ayirma dogrulanamadi. Dosyalari TASIMAYIN.
pause
exit /b 1
