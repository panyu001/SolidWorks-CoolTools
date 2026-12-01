# Cool Tools（SOLIDWORKS Add-in）

SOLIDWORKS 2025 的功能扩展插件。功能区只有一个 **Cool Tools** 选项卡，里面的按钮由“功能目录”决定，
当前包含 2 个功能：

- **生成铜管件**（点位 + 弯曲半径 + 外径/壁厚 → 3D 草图路径 + 扫描实体，支持反向识别）
- **孔位尺寸链**（识别草图里的圆孔/圆环，以最左下孔为基准自动生成链式草图尺寸）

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
      ├─ CopperTube/                功能：生成铜管件
      │  ├─ CopperTubeFeature.cs    功能入口 + 窗体生命周期
      │  ├─ CopperTubeForm.cs       主界面：点位表格、参数、日志
      │  ├─ SketchRecognizer.cs     反向识别：从零件反推点位与参数
      │  ├─ TubeBuilder.cs          建模核心：圆角几何 + 3D 草图 + 扫描
      │  └─ TubePoint.cs            点位数据（mm，相对上一点的偏移）
      ├─ RouteMark/                 功能：线路标记（右键把圆边线/圆面标为管路端点）
      └─ HoleDim/                   功能：孔位尺寸链
         ├─ HoleDimPoint.cs         孔位数据（草图平面局部坐标 mm + 半径）
         ├─ HoleDimRecognizer.cs    识别整圆/同心圆环，换算到草图平面坐标
         ├─ HoleDimBuilder.cs       左下角基准 + 分行串联的草图尺寸链
         ├─ HoleDimFeature.cs       功能入口 + 窗体生命周期
         └─ HoleDimForm.cs          主界面：孔位列表、标注参数、日志
```

插件加载后功能区结构：

```
Cool Tools（选项卡）
├─ [生成铜管件]     ← FeatureCatalog.All[0]
└─ [孔位尺寸链]     ← FeatureCatalog.All[1]
```

另外，零件里选中圆形边线/圆面时，右键菜单会出现「标记为管路起点/终点」「清除线路标记」「查看线路标记」。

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
2. 表格填点位（mm）：第 1 点固定为原点，其余行填**相对上一点**的偏移量（尺寸链）。
   默认 `(0,0,0) → (+100,0,0) → (0,+100,0)`，即一个 90° 直角弯。
3. 设置弯曲半径 R、外径、壁厚（壁厚必须小于外径的一半）。
4. 表格输入或改 R 时会自动做几何预检，结果显示在日志框。
5. 点「生成铜管件」，按下面的顺序执行：
   1. 相对坐标累加成绝对坐标；
   2. 点位依次连线（P0→P1→…→Pn）；
   3. 每个中间拐点用**相切圆弧**过渡（切点距离 `T = R / tan(φ/2)`），两端端点逐段校验，保证圆弧接得上、不断线；
   4. 在 3D 草图里给每个拐点的绝对坐标补一个构造点，并沿 X/Y/Z 标注绝对值
      （圆弧把原始拐点吃掉了，构造点就是那个“两根线交点”的位置）；
   5. 扫描成管件（先「圆形轮廓 + 薄壁」，失败回退「双圆轮廓」）；
   6. 写设计文档 + 计算几何指纹。
6. 「识别当前零件」：优先读设计文档原样恢复；没有设计文档时从 3D 草图几何反推
   （直线是圆角后的切线，相邻直线交点即原始拐点）。

## 设计文档与指纹校验

每个由本插件生成的铜管件都带一份「设计文档」，记录**尺寸链 + 绝对坐标 + 参数 + 几何指纹**：

| 存放位置 | 说明 |
|---|---|
| 零件自定义属性 `CT_Design` | 权威副本，跟着 `.SLDPRT` 走，未保存的零件也能用（JSON，含全部点位） |
| 零件同目录 `<零件名>.cooltools.json` | 人读副本，零件保存后生成 |
| `CT_Hash` / `CT_HashAlgo` | 指纹与算法版本（`sha256-v1`） |
| `CT_Points` / `CT_Radius` / `CT_OuterDia` / `CT_Wall` | 旧版本字段，继续写，兼容老零件 |

指纹 = SHA256(设计意图 + 实际几何)：

- **设计意图**：点位数、每点的相对偏移与绝对坐标、R、外径、壁厚；
- **实际几何**：3D 草图里真实存在的线段/圆弧（端点、圆心、半径，精确到 0.0001 mm，顺序无关）+ 扫描的圆形轮廓直径与壁厚。

打开窗体识别一个铜管件时，日志会给出结论：

```
──── ✔ 哈希校验通过：该零件由 Cool Tools 生成，未检测到人为改动 ────
哈希校验通过：该零件由 Cool Tools 生成，未检测到人为改动。
指纹 1a83e151…2f5e
```

- **⚠ 检测到人为改动**：说明草图或参数被手动改过（拖动端点、改圆弧半径、改扫描直径等），指纹对不上；
- **ℹ 旧版本生成**：只有旧的 `CT_Points`，没有指纹，重新生成一次即可补上；
- **ℹ 没有设计文档**：不是本插件生成的零件，点位只能由几何反推。

### 重新生成 / 加点位

设计文档里还记着生成的**特征名**（`CoolTools_Path` / `CoolTools_Sweep`）。再次点「生成铜管件」时：

1. 先按名字删掉上一次生成的草图与扫描特征（不会堆积几何）；
2. 按当前表格重新画、重新扫描；
3. 生成新的指纹写回设计文档，`CreatedAt` 保留、`UpdatedAt` 刷新。

所以在原零件上增删点位后再点一次生成，就是一次干净的替换，指纹随之更新。

## 使用「孔位尺寸链」

给某个零件草图中的圆孔自动标注链式尺寸，省掉一个个点孔心的重复劳动。

1. 在零件里**双击进入草图编辑状态**（没有进入草图时点按钮会提示）。
2. 点功能区「孔位尺寸链」，窗体打开时会自动识别一次；改动草图后点「重新识别」。
3. 表格列出识别到的孔位：序号、草图平面内的 X/Y（相对草图原点）、直径、类型（圆孔/圆环）。
   **第 1 行黄色高亮的就是基准孔**——所有孔里 X 最小、X 相同再取 Y 最小的那个，也就是最左下角。
4. 调整参数（都有默认值）：
   - **同排判定容差**：Y 相差多少 mm 以内算同一排，默认 0.5；
   - **水平/竖直尺寸偏移**：尺寸线离孔中心的距离，默认 12 mm，尺寸挤在一起时调大；
   - **把基准孔标到草图原点**：勾选后先给基准孔标 X、Y 两个尺寸。
5. 点「生成尺寸链」，规则是：
   - 基准孔 → 草图原点：X、Y 各一个尺寸；
   - 每一排孔内从左到右串联（A→B→C），只标水平方向的 X 距离；
   - 相邻两排之间，用排首孔相对上一排排首孔标竖直 Y 距离。
6. 日志框会列出每个尺寸的结果，跳过/失败的原因也会写明。

注意：

- 只识别**整圆**。圆弧（圆角、腰形孔两端）不算孔。
- **同心双圆会被合并成一个「圆环」孔位**，按一个孔标注。
- 草图必须处于**欠定义**状态。已完全定义或过定义的草图会直接拒绝，避免把草图搞乱。

跳过/失败的常见原因：

- 两个孔的 X（或 Y）坐标相同 → 该方向差值为 0，生成不了尺寸，自动跳过；
- 圆心点选不中 → 回退用 `SelectByID2` 按坐标选，仍失败会在日志里写「失败（选不中）」；
- 草图上已存在同名约束导致过定义 → 日志里会给出提示。

## 日志

出错时先看临时目录：

- `%TEMP%\CoolTools_load.log`（插件加载与功能分发）
- `%TEMP%\CopperTubeAddIn_recognize.log`（识别）
- `%TEMP%\CopperTubeAddIn_build.log`（建模/扫描）
- `%TEMP%\CoolTools_holeDim.log`（孔位识别）
- `%TEMP%\CoolTools_holeDimBuild.log`（尺寸链生成）

排查「孔位尺寸链」识别不到孔时，根目录的 `_probe_sketch.ps1` 可以先单独跑一遍：
打开 SOLIDWORKS 并进入草图后执行

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File _probe_sketch.ps1
```

它只读不写，会打印当前草图的每个整圆、圆心、半径和左下角判定结果。

## 已知限制

- 弯曲半径为全局统一值，不支持每个拐角单独设置。
- 扫描失败时会先试「圆形轮廓 + 薄壁」，失败后回退「双圆轮廓扫描」，两条路都失败只保留 3D 草图。
- `build.bat` / `register.bat` 里的 SOLIDWORKS 路径默认写死，换机器需改或用 `SWDIR` 环境变量覆盖。
- 孔位尺寸链只处理整圆，不支持腰形孔、长圆孔和圆弧；圆环按一个孔标注。
- 尺寸链只做「标注」，不保证草图被完全约束；孔之间原有的水平/垂直约束建议先清掉，否则容易过定义。
- 尺寸线的摆放位置按偏移量统一计算，孔位特别密时可能重叠，需要手工挪动。
