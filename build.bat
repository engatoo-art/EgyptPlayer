@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"
set "NOPAUSE="
if /i "%~1"=="--no-pause" set "NOPAUSE=1"
echo ============================================
echo    Egypt.Player - build
echo ============================================

set "HAS_SDK="
for /f "tokens=1 delims=." %%M in ('dotnet --list-sdks 2^>nul') do (
  if %%M GEQ 10 set "HAS_SDK=1"
)
if not defined HAS_SDK (
  echo.
  echo [!] .NET 10 SDK is not installed.
  echo     Download it from: https://dotnet.microsoft.com/download/dotnet/10.0
  echo     or run:  winget install Microsoft.DotNet.SDK.10
  echo.
  if not defined NOPAUSE pause
  exit /b 1
)

set "APPVER="
for /f "usebackq delims=" %%V in (`powershell -NoProfile -Command "([xml](Get-Content 'src\EgyptPlayer\EgyptPlayer.csproj')).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1"`) do set "APPVER=%%V"
if not defined APPVER set "APPVER=1.0.0"
echo Version %APPVER%

echo.
echo [1/2] Building the player ...
if exist publish rmdir /s /q publish
dotnet publish src\EgyptPlayer\EgyptPlayer.csproj -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o publish
if errorlevel 1 (
  echo [!] Build failed.
  if not defined NOPAUSE pause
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
  if not defined NOPAUSE pause
  exit /b 0
)
"%ISCC%" "/DMyAppVersion=%APPVER%" installer\EgyptPlayer.iss
if errorlevel 1 (
  echo [!] Installer build failed.
  if not defined NOPAUSE pause
  exit /b 1
)
echo.
echo Done!  The installer is in the "dist" folder.
if not defined NOPAUSE pause
