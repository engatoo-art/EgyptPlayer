@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"
echo ============================================
echo    Egypt.Player - restore the update key on a new PC
echo ============================================
echo.
echo Drag the file EgyptPlayer-KEY-BACKUP.pem into this window, then press Enter:
set /p "BACKUP=> "
dotnet run --project tools\ReleaseSigner -c Release -- restore "%CD%" %BACKUP%
echo.
pause
