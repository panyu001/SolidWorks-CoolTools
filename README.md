# Cool Tools（SOLIDWORKS Add-in）

SOLIDWORKS 2025 的功能扩展插件。功能区只有一个 **Cool Tools** 选项卡，里面的按钮由“功能目录”决定，
当前包含 1 个功能：**生成铜管件**（点位 + 弯曲半径 + 外径/壁厚 → 3D 草图路径 + 扫描实体，支持反向识别）。

后续要加功能，见下面「新增一个功能」。

- 平台：Windows x64 / .NET Framework 4.8 / SOLIDWORKS 2025
- 语言：C#（WinForms，无第三方依赖）

## 目录结构

```
solidworks-plugin/
├─ CoolTools.sln                    解决方案
├─ build.bat                        编译脚本（直接用 Roslyn csc，自动收集所有 .cs）
├─ register.bat                     注册/卸载 COM 插件（需管理员）
├─ docs/
│  └─ CoolTools-大纲与流程图.html     框架大纲 + 流程图 + 扩展指南（浏览器打开）
└─ CoolTools/
   ├─ SwAddin.cs                    插件入口：ISwAddin、功能区、按 Key 分发、COM 注册
   ├─ AddinFeature.cs               功能目录：一个按钮 = 一条 AddinFeature
   ├─ Properties/AssemblyInfo.cs    程序集信息
   ├─ CoolTools.csproj              工程文件（SWInteropPath 指向 SOLIDWORKS 安装目录）
   └─ Features/
      └─ CopperTube/                功能：生成铜管件
         ├─ CopperTubeFeature.cs    功能入口 + 窗体生命周期
         ├─ CopperTubeForm.cs       主界面：点位表格、参数、日志
         ├─ SketchRecognizer.cs     反向识别：从零件反推点位与参数
         ├─ TubeBuilder.cs          建模核心：圆角几何 + 3D 草图 + 扫描
         └─ TubePoint.cs            点位数据（mm，相对上一点的偏移）
```

插件加载后功能区结构：

```
Cool Tools（选项卡）
└─ [生成铜管件]   ← 第一个按钮，FeatureCatalog.All[0]
```

## 编译

```bat
build.bat            :: Debug
build.bat Release    :: Release
```

脚本会递归收集 `CoolTools\` 下的所有 `.cs`（自动排除 `bin\`、`obj\`），所以**新增 .cs 文件不用改脚本**。
`SWDIR`（SOLIDWORKS 安装目录）默认为 `D:\Program Files\SOLIDWORKS Corp\SOLIDWORKS`，
换机器可以改脚本里那一行，或先 `set SWDIR=你的目录` 再运行。

输出：`CoolTools\bin\<配置>\CoolTools.dll`

用 Visual Studio 打开 `CoolTools.sln` 也能编译，此时要注意 csproj 里的 `<Compile Include>` 清单
（VS 里新建文件会自动加；直接在文件夹里新建则需手动加一行）。

## 注册

右键「以管理员身份运行」：

```bat
register.bat                :: 注册 Debug 版本
register.bat register Release
register.bat unregister     :: 卸载
```

注册会写入：

- `HKLM\SOFTWARE\SolidWorks\Addins\{GUID}`（无权限时退回 HKCU，Title = Cool Tools）
- `HKLM\SOFTWARE\SolidWorks\AddInsStartup\{GUID}`
- `regasm /codebase` 写入的 COM 注册项

启动 SOLIDWORKS → 工具 → 插件 → 勾选「Cool Tools」。

> 从旧版本（CopperTubeAddIn）升级：插件 GUID 故意保持不变，重新注册会覆盖旧注册项，
> 不需要先手动卸载旧 DLL；SOLIDWORKS 里显示的插件名会变成 Cool Tools。

## 新增一个功能

三步，全部改动都集中在两个文件 + 一个新目录：

1. **写实现**：在 `CoolTools\Features\<功能名>\` 下写代码，暴露一个入口方法（例如
   `public static void Show(ISldWorks app)`）；需要清理资源就再暴露一个 `Close()`。
2. **登记**：在 `AddinFeature.cs` 的 `FeatureCatalog.All` 里加一条：

   ```csharp
   new AddinFeature
   {
       Key = "MyFeature",
       Title = "我的功能",            // 功能区别按钮文字
       Tooltip = "我的功能",
       Description = "按钮提示正文",
       Callback = "OnMyFeature",       // 必须是 SwAddin 上的 public 方法名
       EnableCallback = "OnMyFeatureEnable",
       Run = app => Features.MyFeature.MyFeatureFeature.Show(app),
       Cleanup = Features.MyFeature.MyFeatureFeature.Close   // 没有就写 null
   }
   ```

3. **接回调**：在 `SwAddin.cs` 的「功能回调」区加两个 public 方法：

   ```csharp
   public bool OnMyFeatureEnable() { return _swApp != null; }
   public void OnMyFeature() { Dispatch("MyFeature"); }
   ```

`FeatureCatalog.All` 的数组顺序就是功能区的按钮顺序，把条目放在第一条即成为默认第一个按钮。

## 使用「生成铜管件」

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

出错时先看临时目录：

- `%TEMP%\CoolTools_load.log`（插件加载与功能分发）
- `%TEMP%\CopperTubeAddIn_recognize.log`（识别）
- `%TEMP%\CopperTubeAddIn_build.log`（建模/扫描）

## 已知限制

- 弯曲半径为全局统一值，不支持每个拐角单独设置。
- 扫描失败时会先试「圆形轮廓 + 薄壁」，失败后回退「双圆轮廓扫描」，两条路都失败只保留 3D 草图。
- `build.bat` / `register.bat` 里的 SOLIDWORKS 路径默认写死，换机器需改或用 `SWDIR` 环境变量覆盖。
