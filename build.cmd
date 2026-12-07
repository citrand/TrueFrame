@echo off
rem Builds TrueFrame into the "publish" folder.
rem
rem   build            the regular build: no debug files, and the log holds errors only
rem   build debug      logs everything, as it is, for investigating on your own machine
rem   build masked     logs everything, with the names of files and folders masked,
rem                    for a log that is handed to someone else
rem   build package    the regular build as a single TrueFrame.exe that holds the .NET runtime,
rem                    for a computer without .NET: a folder and a zip file of it in "dist"
rem
rem The version of a build is the day it was made, such as 2026.12.6.
setlocal
cd /d "%~dp0"

set VARIANT=%~1
if "%VARIANT%"=="" set VARIANT=release

set OUT=publish
set RUNTIME=--self-contained false
if /i "%VARIANT%"=="release" (
  set LOG=minimal
  set SYMBOLS=-p:DebugType=none -p:DebugSymbols=false
) else if /i "%VARIANT%"=="debug" (
  set LOG=full
  set SYMBOLS=
) else if /i "%VARIANT%"=="masked" (
  set LOG=masked
  set SYMBOLS=
) else if /i "%VARIANT%"=="package" (
  set LOG=minimal
  set SYMBOLS=-p:DebugType=none -p:DebugSymbols=false
  rem One executable that holds the program, its libraries and the .NET runtime, compressed.
  set RUNTIME=--self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
) else (
  echo Usage: build [release ^| debug ^| masked ^| package]
  exit /b 2
)

tasklist /fi "imagename eq TrueFrame.exe" 2>nul | find /i "TrueFrame.exe" >nul
if not errorlevel 1 (
  echo TrueFrame is running. Close it first: it keeps its files open.
  exit /b 1
)

for /f %%i in ('powershell -NoProfile -Command "Get-Date -Format yyyy.M.d"') do set VERSION=%%i
if "%VERSION%"=="" (
  echo Could not tell today's date for the version.
  exit /b 1
)

if /i "%VARIANT%"=="package" set OUT=dist\TrueFrame-%VERSION%

if exist "%OUT%" rmdir /s /q "%OUT%"
dotnet publish src\TrueFrame.App\TrueFrame.App.csproj -c Release -r win-x64 %RUNTIME% -p:Version=%VERSION% -p:TrueFrameLog=%LOG% %SYMBOLS% -o "%OUT%" --nologo -v:minimal
if errorlevel 1 (
  echo Build failed.
  exit /b 1
)

rem Some packages bring debug files of their own; the regular build goes without any.
if /i not "%VARIANT%"=="debug" if /i not "%VARIANT%"=="masked" del /q "%OUT%\*.pdb" 2>nul

if /i "%VARIANT%"=="package" goto package

echo.
echo Built the %VARIANT% variant, version %VERSION%, into "%~dp0%OUT%".
echo Start SteamVR, then run %OUT%\register.cmd once to have TrueFrame start with SteamVR.
exit /b 0

:package
rem What a copy that is handed on has to carry: the licenses, and how to use it.
copy /y LICENSE "%OUT%\LICENSE.txt" >nul
copy /y README.md "%OUT%\README.md" >nul
xcopy /y /i /q docs "%OUT%\docs" >nul
copy /y src\TrueFrame.Overlay\Vendor\OpenVR\LICENSE "%OUT%\LICENSE-OpenVR.txt" >nul
if errorlevel 1 (
  echo Could not copy the license files.
  exit /b 1
)

set ZIP=dist\TrueFrame-%VERSION%-win-x64.zip
if exist "%ZIP%" del /q "%ZIP%"
powershell -NoProfile -Command "Compress-Archive -Path '%OUT%' -DestinationPath '%ZIP%'"
if errorlevel 1 (
  echo Could not make the zip file.
  exit /b 1
)

echo.
echo Built the package, version %VERSION%, into "%~dp0%OUT%"
echo and "%~dp0%ZIP%". It runs without .NET installed.
exit /b 0
