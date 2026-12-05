@echo off
rem Registers TrueFrame with SteamVR. SteamVR has to be running.
setlocal
cd /d "%~dp0"
if not exist TrueFrame.exe (
  echo TrueFrame.exe is not in this folder.
  pause
  exit /b 1
)
del register.log 2>nul
start "" /wait TrueFrame.exe --register
if exist register.log (
  type register.log
  echo.
) else (
  echo TrueFrame did not report a result.
)
pause
