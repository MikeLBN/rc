@echo off
rem Builds rc.exe (+ Tests.exe) with the C# compiler that ships with Windows (.NET Framework 4.x),
rem and rc-shell.dll if a Microsoft C++ compiler (cl.exe) is available, e.g. from a
rem "x64 Native Tools Command Prompt for VS". Output goes to the "build" folder.
rem   build.bat        build
rem   build.bat test   build and run the tests
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist build mkdir build

echo Building rc.exe ...
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /out:build\rc.exe /win32icon:src\rc.ico /win32manifest:src\rc.manifest ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll src\*.cs
if errorlevel 1 exit /b 1

echo Building Tests.exe ...
"%CSC%" /nologo /target:exe /out:build\Tests.exe /r:build\rc.exe ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll tests\*.cs
if errorlevel 1 exit /b 1

where cl >nul 2>nul
if errorlevel 1 (
  echo Skipping rc-shell.dll - no C++ compiler found. Use a "x64 Native Tools Command Prompt for VS".
) else (
  echo Building rc-shell.dll ...
  cl /nologo /O2 /EHsc /LD /MT /DUNICODE /D_UNICODE /Fobuild\ shell\rcshell.cpp /Fe:build\rc-shell.dll ^
     /link /DEF:shell\rcshell.def shell32.lib ole32.lib user32.lib advapi32.lib gdi32.lib
  if errorlevel 1 exit /b 1
  del /q build\rc-shell.exp build\rc-shell.lib build\rcshell.obj 2>nul
)

if /i "%~1"=="test" (
  echo Running tests ...
  build\Tests.exe
  if errorlevel 1 exit /b 1
)
echo Done - see the build folder.
