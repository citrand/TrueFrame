@echo off
rem Builds TrueFrame into the "publish" folder.
rem
rem   build            the regular build: no debug files, and the log holds errors only
rem   build debug      logs everything, as it is, for investigating on your own machine
rem   build masked     logs everything, with the names of files and folders masked,
rem                    for a log that is handed to someone else
setlocal
cd /d "%~dp0"

set VARIANT=%~1
if "%VARIANT%"=="" set VARIANT=release

if /i "%VARIANT%"=="release" (
  set LOG=minimal
  set SYMBOLS=-p:DebugType=none -p:DebugSymbols=false
) else if /i "%VARIANT%"=="debug" (
  set LOG=full
  set SYMBOLS=
) else if /i "%VARIANT%"=="masked" (
  set LOG=masked
  set SYMBOLS=
) else (
  echo Usage: build [release ^| debug ^| masked]
  exit /b 2
)

tasklist /fi "imagename eq TrueFrame.exe" 2>nul | find /i "TrueFrame.exe" >nul
if not errorlevel 1 (
  echo TrueFrame is running. Close it first: it keeps the files in "publish" open.
  exit /b 1
)

if exist publish rmdir /s /q publish
dotnet publish src\TrueFrame.App\TrueFrame.App.csproj -c Release -r win-x64 --self-contained false -p:TrueFrameLog=%LOG% %SYMBOLS% -o publish --nologo -v:minimal
if errorlevel 1 (
  echo Build failed.
  exit /b 1
)

rem Some packages bring debug files of their own; the regular build goes without any.
if /i "%VARIANT%"=="release" del /q publish\*.pdb 2>nul

echo.
echo Built the %VARIANT% variant into "%~dp0publish".
echo Start SteamVR, then run publish\register.cmd once to have TrueFrame start with SteamVR.
