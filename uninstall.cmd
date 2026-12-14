@echo off
rem Removes rc: the right-drag menu, this folder, and (if you want) its settings and logs.
setlocal EnableExtensions
set "DIR=%~dp0"
set "DIR=%DIR:~0,-1%"

echo.
echo   This removes rc from "%DIR%"
echo   and RC Copy / RC Move from the right-drag menu.
echo.
choice /C YN /M "  Uninstall rc"
if errorlevel 2 exit /b 0

if exist "%DIR%\rc.exe" start "" /wait "%DIR%\rc.exe" -unregister -quiet
echo   Right-drag menu removed.

echo.
echo   Explorer keeps rc-shell.dll loaded until it restarts - only then can the file be deleted.
choice /C YN /M "  Restart Explorer now? Open Explorer windows will close"
if errorlevel 2 (
  set "KEEPDLL=1"
) else (
  call :restart_explorer
)

set "DATA=%LOCALAPPDATA%\rc"
if exist "%DATA%" (
  echo.
  choice /C YN /M "  Also delete rc's settings, logs and queue (%DATA%)"
  if not errorlevel 2 rd /s /q "%DATA%" 2>nul
)

echo.
if defined KEEPDLL (
  del /q "%DIR%\rc.exe" "%DIR%\README.md" "%DIR%\*.old-*" 2>nul
  echo   rc-shell.dll is still in use. Delete "%DIR%" after you sign out or restart Explorer.
  pause
  exit /b 0
)
echo   rc is uninstalled.
pause
rem delete this folder, including this script
cd /d "%TEMP%"
(goto) 2>nul & rd /s /q "%DIR%"
exit /b 0

:restart_explorer
echo   Restarting Explorer...
taskkill /f /im explorer.exe >nul 2>&1
timeout /t 2 /nobreak >nul
tasklist /fi "imagename eq explorer.exe" | find /i "explorer.exe" >nul || start "" explorer.exe
timeout /t 1 /nobreak >nul
exit /b 0
