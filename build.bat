@echo off
chcp 65001 >nul
setlocal enabledelayedexpansion

rem 直接用 VS 自带的 Roslyn 编译器编译，不依赖 .NET SDK / .NET Framework 目标包。
rem 用法: build.bat [Debug|Release]
rem 输出: CopperTubeAddIn\bin\<配置>\CopperTubeAddIn.dll

set "CONFIG=%~1"
if "%CONFIG%"=="" set "CONFIG=Debug"

set "ROOT=%~dp0"
set "PROJ=%ROOT%CopperTubeAddIn"
set "OUT=%PROJ%\bin\%CONFIG%"

rem ---- SOLIDWORKS 安装目录（换机器改这里）----
set "SWDIR=D:\Program Files\SOLIDWORKS Corp\SOLIDWORKS"

set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
set "CSC=C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe"
if not exist "%CSC%" set "CSC=%FW%\csc.exe"

if not exist "%CSC%" (
    echo [错误] 找不到 C# 编译器 csc.exe
    exit /b 1
)
if not exist "%SWDIR%\SolidWorks.Interop.sldworks.dll" (
    echo [错误] 找不到 SOLIDWORKS Interop: %SWDIR%
    echo 请修改本脚本里的 SWDIR。
    exit /b 1
)

if not exist "%OUT%" mkdir "%OUT%"

"%CSC%" /nologo /target:library /platform:x64 /langversion:7.3 /codepage:65001 /nostdlib+ ^
 /warn:4 /optimize- /debug:portable ^
 /out:"%OUT%\CopperTubeAddIn.dll" ^
 /r:"%FW%\mscorlib.dll" ^
 /r:"%FW%\System.dll" ^
 /r:"%FW%\System.Core.dll" ^
 /r:"%FW%\System.Drawing.dll" ^
 /r:"%FW%\System.Windows.Forms.dll" ^
 /r:"%FW%\Microsoft.CSharp.dll" ^
 /r:"%SWDIR%\SolidWorks.Interop.sldworks.dll" ^
 /r:"%SWDIR%\SolidWorks.Interop.swconst.dll" ^
 /r:"%SWDIR%\SolidWorks.Interop.swpublished.dll" ^
 "%PROJ%\Properties\AssemblyInfo.cs" ^
 "%PROJ%\TubePoint.cs" ^
 "%PROJ%\SketchRecognizer.cs" ^
 "%PROJ%\TubeBuilder.cs" ^
 "%PROJ%\CopperTubeForm.cs" ^
 "%PROJ%\SwAddin.cs"

if errorlevel 1 (
    echo.
    echo [失败] 编译出错。
    exit /b 1
)

echo.
echo [成功] 已生成 %OUT%\CopperTubeAddIn.dll
echo 下一步: 右键"以管理员身份运行" register.bat %CONFIG%
