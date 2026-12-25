@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"
echo ============================================
echo    Egypt.Player - create the update key
echo    (once only, on YOUR computer)
echo ============================================
echo.
dotnet run --project tools\ReleaseSigner -c Release -- keygen "%CD%"
echo.
pause
