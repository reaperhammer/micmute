@echo off
setlocal
REM MicMute 2 - Zero-Dependency Build Script
REM Uses Windows built-in .NET Framework 4.x C# compiler (no SDK install required).

set "NO_PAUSE=0"
if /I "%~1"=="--no-pause" set "NO_PAUSE=1"
if /I "%CI%"=="true" set "NO_PAUSE=1"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

if not exist "%CSC%" (
    echo ERROR: .NET Framework 4.0+ compiler not found.
    echo Expected at: %CSC%
    if "%NO_PAUSE%"=="0" pause
    exit /b 1
)

if exist "%~dp0micmute\MicMute.cs" (
    set "SRC=%~dp0micmute\MicMute.cs"
    set "OUT=%~dp0micmute\MicMute2.exe"
    set "ICO=%~dp0micmute\mic_on.ico"
) else (
    set "SRC=%~dp0MicMute.cs"
    set "OUT=%~dp0MicMute2.exe"
    set "ICO=%~dp0mic_on.ico"
)

if not exist "%SRC%" (
    echo ERROR: MicMute.cs not found at "%SRC%"
    if "%NO_PAUSE%"=="0" pause
    exit /b 1
)

if exist "%OUT%" del /f /q "%OUT%" >nul 2>&1

echo Building MicMute2.exe...
if exist "%ICO%" (
    "%CSC%" /out:"%OUT%" /win32icon:"%ICO%" /target:winexe /platform:anycpu /optimize+ /warn:4 /nologo "%SRC%"
) else (
    "%CSC%" /out:"%OUT%" /target:winexe /platform:anycpu /optimize+ /warn:4 /nologo "%SRC%"
)

if errorlevel 1 (
    echo FAILED: Compiler reported errors while building MicMute2.exe.
    if "%NO_PAUSE%"=="0" pause
    exit /b 1
)

if exist "%OUT%" (
    echo SUCCESS: MicMute2.exe built successfully.
    echo %OUT%
) else (
    echo FAILED: Build did not produce MicMute2.exe.
    if "%NO_PAUSE%"=="0" pause
    exit /b 1
)

if "%NO_PAUSE%"=="0" pause
exit /b 0
