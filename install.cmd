@echo off
rem Installs rc for the current user (no admin needed):
rem   copies rc.exe, rc-shell.dll, uninstall.cmd and README.md to %LOCALAPPDATA%\Programs\rc
rem   (or to the folder given:  install.cmd "C:\Tools\rc"), adds RC Copy / RC Move to the
rem   right-drag menu and offers to restart Explorer.
setlocal EnableExtensions
set "SRC=%~dp0"
set "DEST=%~1"
if "%DEST%"=="" set "DEST=%LOCALAPPDATA%\Programs\rc"
if "%DEST:~-1%"=="\" set "DEST=%DEST:~0,-1%"

if not exist "%SRC%rc.exe" (
  echo rc.exe was not found next to install.cmd - unzip the whole rc.zip first.
  goto :fail
)

echo.
echo   Installing rc to "%DEST%"
echo.
if not exist "%DEST%" mkdir "%DEST%" || goto :fail

rem A running rc.exe or an rc-shell.dll loaded by Explorer can't be overwritten, but can be renamed.
set "UPGRADE="
for %%F in (rc.exe rc-shell.dll) do (
  if exist "%DEST%\%%F" (
    set "UPGRADE=1"
    ren "%DEST%\%%F" "%%F.old-%RANDOM%%RANDOM%" 2>nul
  )
)
for %%F in (rc.exe rc-shell.dll uninstall.cmd README.md) do (
  if exist "%SRC%%%F" copy /y "%SRC%%%F" "%DEST%\" >nul || goto :fail
)

start "" /wait "%DEST%\rc.exe" -register -quiet
if errorlevel 1 (
  echo   Could not register the right-drag menu. Run  "%DEST%\rc.exe" -register  to see why.
) else (
  echo   Right-drag menu added: RC Copy / RC Move
)

echo.
echo   rc.exe:     "%DEST%\rc.exe"
echo   Uninstall:  "%DEST%\uninstall.cmd"
echo   Update:     "%DEST%\rc.exe" -update
echo.
if defined UPGRADE (
  echo   Explorer still uses the old right-drag menu until it restarts.
) else (
  echo   Explorer picks up the right-drag menu at once; restarting it makes sure.
)
choice /C YN /M "  Restart Explorer now? Open Explorer windows will close"
if errorlevel 2 goto :done
call :restart_explorer

:done
echo.
echo   Done.
pause
exit /b 0

:fail
echo.
echo   Installation failed.
pause
exit /b 1

:restart_explorer
echo   Restarting Explorer...
taskkill /f /im explorer.exe >nul 2>&1
timeout /t 2 /nobreak >nul
tasklist /fi "imagename eq explorer.exe" | find /i "explorer.exe" >nul || start "" explorer.exe
exit /b 0
