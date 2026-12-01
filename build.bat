@echo off
chcp 65001 >nul
setlocal enabledelayedexpansion

rem 直接用 VS 自带的 Roslyn 编译器编译，不依赖 .NET SDK / .NET Framework 目标包。
rem 自动收集 CoolTools\ 下所有 .cs（排除 bin\ 与 obj\），新加功能文件不用再改本脚本。
rem 用法: build.bat [Debug|Release]
rem 输出: CoolTools\bin\<配置>\CoolTools.dll

set "CONFIG=%~1"
if "%CONFIG%"=="" set "CONFIG=Debug"

set "ROOT=%~dp0"
set "PROJ=%ROOT%CoolTools"
set "OUT=%PROJ%\bin\%CONFIG%"

rem ---- SOLIDWORKS 安装目录（换机器改这里，或在命令行先 set SWDIR=...）----
if not defined SWDIR set "SWDIR=D:\Program Files\SOLIDWORKS Corp\SOLIDWORKS"

set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
set "CSC=C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe"
if not exist "%CSC%" set "CSC=%FW%\csc.exe"

if not exist "%CSC%" (
    echo [错误] 找不到 C# 编译器 csc.exe
    exit /b 1
)
if not exist "%SWDIR%\SolidWorks.Interop.sldworks.dll" (
    echo [错误] 找不到 SOLIDWORKS Interop: %SWDIR%
    echo 请修改本脚本里的 SWDIR，或先 set SWDIR=你的安装目录。
    exit /b 1
)

if not exist "%OUT%" mkdir "%OUT%"

rem ---- 收集源文件：递归所有 .cs，跳过 bin\ 与 obj\ ----
set "SRC="
for /r "%PROJ%" %%f in (*.cs) do (
    set "P=%%~ff"
    if "!P:\bin\=!"=="!P!" if "!P:\obj\=!"=="!P!" set SRC=!SRC! "%%~ff"
)

if not defined SRC (
    echo [错误] 没有找到任何 .cs 源文件: %PROJ%
    exit /b 1
)

"%CSC%" /nologo /target:library /platform:x64 /langversion:7.3 /codepage:65001 /nostdlib+ ^
 /warn:4 /optimize- /debug:portable ^
 /out:"%OUT%\CoolTools.dll" ^
 /r:"%FW%\mscorlib.dll" ^
 /r:"%FW%\System.dll" ^
 /r:"%FW%\System.Core.dll" ^
 /r:"%FW%\System.Drawing.dll" ^
 /r:"%FW%\System.Windows.Forms.dll" ^
 /r:"%FW%\Microsoft.CSharp.dll" ^
 /r:"%FW%\System.Web.Extensions.dll" ^
 /r:"%SWDIR%\SolidWorks.Interop.sldworks.dll" ^
 /r:"%SWDIR%\SolidWorks.Interop.swconst.dll" ^
 /r:"%SWDIR%\SolidWorks.Interop.swpublished.dll" ^
 !SRC!

if errorlevel 1 (
    echo.
    echo [失败] 编译出错。
    exit /b 1
)

echo.
echo [成功] 已生成 %OUT%\CoolTools.dll
echo 下一步: 右键"以管理员身份运行" register.bat %CONFIG%
