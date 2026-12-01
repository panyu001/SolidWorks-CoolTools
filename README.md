# 铜管件生成器（SOLIDWORKS Add-in）

在 SOLIDWORKS 2025 中按「点位 + 弯曲半径 + 外径/壁厚」一键生成铜管件（3D 草图路径 + 扫描实体），
也可以反向从当前零件识别点位，改完再重新生成。

- 平台：Windows x64 / .NET Framework 4.8 / SOLIDWORKS 2025
- 语言：C#（WinForms 界面，无第三方依赖）

## 目录结构

```
solidworks-plugin/
├─ CopperTubeAddIn.sln           解决方案
├─ build.bat                     编译脚本（直接用 Roslyn csc，不依赖 .NET SDK）
├─ register.bat                  注册/卸载 COM 插件（需管理员）
├─ docs/
│  └─ 铜管件生成器-大纲与流程图.html   项目结构大纲 + 流程图（浏览器打开）
└─ CopperTubeAddIn/
   ├─ SwAddin.cs                 插件入口：ISwAddin、命令组、COM 注册
   ├─ CopperTubeForm.cs          主界面：点位表格、参数、日志、识别/生成按钮
   ├─ SketchRecognizer.cs        逆向识别：从零件反推点位与参数
   ├─ TubeBuilder.cs             建模核心：圆角几何 + 3D 草图 + 扫描
   ├─ TubePoint.cs               点位数据（mm，相对上一点的偏移）
   ├─ Properties/AssemblyInfo.cs 程序集信息
   └─ CopperTubeAddIn.csproj     工程文件（SWInteropPath 指向 SOLIDWORKS 安装目录）
```

## 编译

```bat
build.bat            :: Debug
build.bat Release    :: Release
```

脚本里的 `SWDIR`（SOLIDWORKS 安装目录）默认是
`D:\Program Files\SOLIDWORKS Corp\SOLIDWORKS`，换机器改这一行，或改用 Visual Studio 打开 sln
并在工程属性里设置 `SWInteropPath`。

输出：`CopperTubeAddIn\bin\<配置>\CopperTubeAddIn.dll`

## 注册

右键「以管理员身份运行」：

```bat
register.bat                :: 注册 Debug 版本
register.bat register Release
register.bat unregister     :: 卸载
```

注册会写入：

- `HKLM\SOFTWARE\SolidWorks\Addins\{GUID}`（无权限时退回 HKCU）
- `HKLM\SOFTWARE\SolidWorks\AddInsStartup\{GUID}`
- `regasm /codebase` 写入的 COM 注册项

启动 SOLIDWORKS → 工具 → 插件 → 勾选「铜管件生成器」。
功能区出现「铜管件生成器」选项卡和「生成铜管件」按钮。

## 使用

1. 点击「生成铜管件」打开界面。
2. 表格填点位（mm）：第 1 点固定为原点，其余行填**相对上一点**的偏移量。
   默认 `(0,0,0) → (+100,0,0) → (0,+100,0)`，即一个 90° 直角弯。
3. 设置弯曲半径 R、外径、壁厚（壁厚必须小于外径的一半）。
4. 表格输入或改 R 时会自动做几何预检，结果显示在日志框。
5. 点「生成铜管件」：预检通过后在当前零件（空白零件）中画 3D 草图并扫描成实体；
   同时把点位与参数写入零件自定义属性 `CT_Points / CT_Radius / CT_OuterDia / CT_Wall`。
6. 「识别当前零件」：有上述属性时原样恢复；否则从 3D 草图几何反推点位
   （直线是圆角后的切线，相邻直线交点即原始拐点）。

## 日志

出错时先看临时目录里的日志文件：

- `%TEMP%\CopperTubeAddIn_load.log`（插件加载）
- `%TEMP%\CopperTubeAddIn_recognize.log`（识别）
- `%TEMP%\CopperTubeAddIn_build.log`（建模/扫描）

## 已知限制

- 弯曲半径为全局统一值，不支持每个拐角单独设置。
- 扫描失败时会先试「圆形轮廓 + 薄壁」，失败后回退「双圆轮廓扫描」，两条路都失败只保留 3D 草图。
- `build.bat` 与 `register.bat` 里的 SOLIDWORKS 路径写死为默认安装目录，换机器需修改。
