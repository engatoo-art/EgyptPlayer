@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"
echo ============================================
echo    Egypt.Player - build + sign a new version
echo ============================================
call build.bat --no-pause
if errorlevel 1 goto failed
if not exist dist\*.exe goto failed
echo.
echo [3/3] Signing ...
dotnet run --project tools\ReleaseSigner -c Release -- sign "%CD%"
if errorlevel 1 goto failed
start "" explorer "%CD%\upload"
echo.
echo Done. Upload everything in the "upload" folder to  public_html/Egyptplayer
pause
exit /b 0

:failed
echo.
echo [!] Something went wrong - nothing was published.
pause
exit /b 1
