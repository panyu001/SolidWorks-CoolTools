@echo off
setlocal

rem Usage:
rem   register.bat                       register Debug build
rem   register.bat register Release      register Release build
rem   register.bat unregister            unregister (admin required)
rem Must run as Administrator: writes HKLM\SOFTWARE\SolidWorks and HKCR via regasm.

set "MODE=%~1"
if "%MODE%"=="" set "MODE=register"
if /i "%MODE%"=="register" goto run
if /i "%MODE%"=="unregister" goto run

echo Usage: register.bat [register/unregister] [Debug/Release]
pause
exit /b 1

:run
net session >nul 2>&1
if errorlevel 1 (
    echo [ERROR] Please right-click this file and choose "Run as administrator".
    pause
    exit /b 1
)

set "CONFIG=%~2"
if "%CONFIG%"=="" set "CONFIG=Debug"

set "OUT=%~dp0CopperTubeAddIn\bin\%CONFIG%"
set "DLL=%OUT%\CopperTubeAddIn.dll"
set "REGASM=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe"
set "SWDIR=D:\Program Files\SOLIDWORKS Corp\SOLIDWORKS"

if not exist "%REGASM%" (
    echo [ERROR] 64-bit RegAsm not found: %REGASM%
    pause
    exit /b 1
)

if not exist "%DLL%" (
    echo [ERROR] DLL not found: %DLL%
    echo Build with build.bat %CONFIG% first, platform x64.
    pause
    exit /b 1
)

rem RegAsm must resolve the interop assemblies when it loads the add-in.
if /i "%MODE%"=="register" (
    if not exist "%SWDIR%\SolidWorks.Interop.swpublished.dll" (
        echo [ERROR] SOLIDWORKS interop not found: %SWDIR%
        pause
        exit /b 1
    )
    copy /y "%SWDIR%\SolidWorks.Interop.sldworks.dll" "%OUT%\" >nul
    copy /y "%SWDIR%\SolidWorks.Interop.swconst.dll" "%OUT%\" >nul
    copy /y "%SWDIR%\SolidWorks.Interop.swpublished.dll" "%OUT%\" >nul
)

if /i "%MODE%"=="unregister" (
    "%REGASM%" /unregister "%DLL%"
    echo.
    echo Unregistered. Restart SOLIDWORKS to refresh the add-in list.
) else (
    "%REGASM%" /codebase "%DLL%"
    echo.
    echo Registered. Start SOLIDWORKS 2025, Tools - Add-Ins, enable the add-in.
)

echo.
pause
