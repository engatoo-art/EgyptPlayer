@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"
echo ============================================
echo    Egypt.Player - build
echo ============================================

where dotnet >nul 2>nul
if errorlevel 1 (
  echo.
  echo [!] .NET 8 SDK is not installed.
  echo     Download it from: https://dotnet.microsoft.com/download/dotnet/8.0
  echo.
  pause
  exit /b 1
)

echo.
set "UPDATE_REPO="
if exist repo.txt set /p UPDATE_REPO=<repo.txt
set "REPO_ARG="
if defined UPDATE_REPO set "REPO_ARG=-p:UpdateRepo=%UPDATE_REPO%"
echo [1/2] Building the player ...
if exist publish rmdir /s /q publish
dotnet publish src\EgyptPlayer\EgyptPlayer.csproj -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true %REPO_ARG% -o publish
if errorlevel 1 (
  echo [!] Build failed.
  pause
  exit /b 1
)
echo     OK: publish\EgyptPlayer.exe - portable version

echo.
echo [2/2] Building the installer ...
set "ISCC="
for %%P in ("%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" "%ProgramFiles%\Inno Setup 6\ISCC.exe" "%LocalAppData%\Programs\Inno Setup 6\ISCC.exe" "%ProgramFiles(x86)%\Inno Setup 7\ISCC.exe" "%ProgramFiles%\Inno Setup 7\ISCC.exe" "%LocalAppData%\Programs\Inno Setup 7\ISCC.exe") do (
  if exist %%P set "ISCC=%%~P"
)
if not defined ISCC (
  echo     Inno Setup not found - skipping the installer.
  echo     Get it from https://jrsoftware.org/isdl.php then run build.bat again.
  echo     The portable player is ready in the "publish" folder.
  pause
  exit /b 0
)
"%ISCC%" installer\EgyptPlayer.iss
if errorlevel 1 (
  echo [!] Installer build failed.
  pause
  exit /b 1
)
echo.
echo Done!  The installer is in the "dist" folder.
pause
