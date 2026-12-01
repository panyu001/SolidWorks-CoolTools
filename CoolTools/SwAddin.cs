using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SolidWorks.Interop.swpublished;

namespace CoolTools
{
    /// <summary>
    /// SOLIDWORKS 插件入口。COM 可见，regasm 注册后由 SOLIDWORKS 通过 ISwAddin 加载。
    /// 功能区只有一个「Cool Tools」选项卡，按钮由 <see cref="FeatureCatalog"/> 决定，
    /// 新增功能只需要往目录里加一条 + 加一个同名 public 回调方法。
    /// </summary>
    [Guid(ClassId)]
    [ComVisible(true)]
    [ProgId("CoolTools.SwAddin")]
    // SetAddinCallbackInfo2 要求回调对象能转为 IDispatch（按方法名回调 OnXxx）。
    // 实测 ClassInterface(None) 即使加 ComDefaultInterface 也拿不到 IDispatch，必须用 AutoDispatch。
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    public class SwAddin : ISwAddin
    {
        // 插件唯一 GUID：固定不要改。改名 Cool Tools 时故意沿用旧 GUID，
        // 这样重新注册会直接覆盖旧的注册项，不需要先手动卸载。
        public const string ClassId = "2C9B7E14-5A3D-4F86-9C21-7D4E8B1A6F30";

        private const string AddinTitle = "Cool Tools";
        private const string AddinDescription = "SOLIDWORKS 功能扩展集合";
        private const int CommandGroupId = 21315;

        private ISldWorks _swApp;
        private int _addinId;
        private ICommandManager _cmdMgr;
        private ICommandGroup _cmdGroup;

        /// <summary>右键菜单项：[0]=菜单项 id，[1]=选择类型（swSelectType_e），卸载时要按这个配对移除。</summary>
        private readonly System.Collections.Generic.List<int[]> _popupItems =
            new System.Collections.Generic.List<int[]>();

        #region ISwAddin

        public bool ConnectToSW(object ThisSW, int Cookie)
        {
            try
            {
                Log("ConnectToSW 开始, ThisSW=" + (ThisSW == null ? "null" : ThisSW.GetType().FullName) + ", Cookie=" + Cookie);

                _swApp = ThisSW as ISldWorks;
                if (_swApp == null)
                {
                    throw new InvalidCastException("ThisSW 无法转换为 ISldWorks，实际类型：" +
                        (ThisSW == null ? "null" : ThisSW.GetType().FullName));
                }
                Log("步骤1: ISldWorks 转换成功");

                _addinId = Cookie;
                bool cb = _swApp.SetAddinCallbackInfo2(0, this, _addinId);
                Log("步骤2: SetAddinCallbackInfo2=" + cb);

                CreateCommandGroup();
                Log("步骤3: 命令组创建成功，功能数=" + FeatureCatalog.All.Length);

                // 右键菜单失败不能拖垮整个插件加载
                try { CreateRouteMarkContextMenu(); }
                catch (Exception ex) { Log("创建线路标记右键菜单失败: " + ex.Message); }

                return true;
            }
            catch (Exception ex)
            {
                Log("加载失败: " + ex);
                MessageBox.Show(AddinTitle + " 加载失败：" + ex.Message, AddinTitle,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        internal static void Log(string message)
        {
            try
            {
                string path = Path.Combine(Path.GetTempPath(), "CoolTools_load.log");
                using (var writer = new StreamWriter(path, true, Encoding.UTF8))
                {
                    writer.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " " + message);
                }
            }
            catch
            {
                // 写日志失败不能影响插件加载
            }
        }

        public bool DisconnectFromSW()
        {
            try
            {
                foreach (AddinFeature feature in FeatureCatalog.All)
                {
                    if (feature.Cleanup == null) continue;
                    try { feature.Cleanup(); }
                    catch { }
                }

                RemoveRouteMarkContextMenu();

                if (_cmdMgr != null)
                {
                    _cmdMgr.RemoveCommandGroup2(CommandGroupId, true);
                }
            }
            catch
            {
                // 退出时不再弹窗干扰
            }

            _cmdGroup = null;
            _cmdMgr = null;
            _swApp = null;

            GC.Collect();
            GC.WaitForPendingFinalizers();
            return true;
        }

        #endregion

        #region 命令

        private void CreateCommandGroup()
        {
            int errors = 0;
            _cmdMgr = _swApp.GetCommandManager(_addinId);
            Log("步骤3a: GetCommandManager ok=" + (_cmdMgr != null));

            _cmdGroup = _cmdMgr.CreateCommandGroup2(CommandGroupId, AddinTitle, AddinDescription,
                "SOLIDWORKS 功能扩展集合", -1, true, ref errors);
            Log("步骤3b: CreateCommandGroup2 ok=" + (_cmdGroup != null) + ", errors=" + errors);

            AddinFeature[] features = FeatureCatalog.All;
            int[] cmdIds = new int[features.Length];
            int flags = (int)swCommandItemType_e.swMenuItem | (int)swCommandItemType_e.swToolbarItem;

            for (int i = 0; i < features.Length; i++)
            {
                AddinFeature f = features[i];
                // Position 传 -1 时按调用顺序排列，数组顺序即按钮顺序
                cmdIds[i] = _cmdGroup.AddCommandItem2(f.Title, -1, f.Tooltip, f.Description, 0,
                    f.Callback, f.EnableCallback, i, flags);
                Log("步骤3c: AddCommandItem2[" + i + "] " + f.Title + " -> " + f.Callback +
                    ", itemId=" + cmdIds[i]);
            }

            _cmdGroup.HasToolbar = true;
            _cmdGroup.HasMenu = true;
            _cmdGroup.Activate();
            Log("步骤3d: Activate ok");

            // 旧式菜单/工具栏在 SOLIDWORKS 2025 默认功能区里不显示，
            // 必须显式创建 CommandManager 选项卡和按钮。
            int[] textStyles = new int[cmdIds.Length];
            for (int i = 0; i < textStyles.Length; i++)
            {
                textStyles[i] = (int)swCommandTabButtonTextDisplay_e.swCommandTabButton_TextBelow;
            }

            int[] docTypes = new int[]
            {
                (int)swDocumentTypes_e.swDocPART,
                (int)swDocumentTypes_e.swDocASSEMBLY,
                (int)swDocumentTypes_e.swDocDRAWING
            };

            foreach (int docType in docTypes)
            {
                ICommandTab tab = _cmdMgr.GetCommandTab(docType, AddinTitle);
                if (tab == null) tab = _cmdMgr.AddCommandTab(docType, AddinTitle);
                if (tab == null) continue;

                if (tab.GetCommandTabBoxCount() == 0)
                {
                    ICommandTabBox box = tab.AddCommandTabBox();
                    box.AddCommands(cmdIds, textStyles);
                }
            }
            Log("步骤3e: CommandManager 选项卡已创建");
        }

        /// <summary>按功能 Key 分发。所有 public 回调最终都汇到这里。</summary>
        private void Dispatch(string key)
        {
            foreach (AddinFeature feature in FeatureCatalog.All)
            {
                if (!string.Equals(feature.Key, key, StringComparison.Ordinal)) continue;
                try
                {
                    feature.Run(_swApp);
                }
                catch (Exception ex)
                {
                    Log("功能 " + key + " 执行失败: " + ex);
                    MessageBox.Show("打开「" + feature.Title + "」失败：" + ex.Message, AddinTitle,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return;
            }

            Log("未找到功能: " + key);
        }

        #endregion

        #region 右键菜单（线路标记）

        /// <summary>
        /// 线路标记的右键入口：零件和装配体里，选中「边线」或「面」时才出现，
        /// 选中的东西是不是圆/圆柱，由启用回调 <see cref="OnRouteMarkEnable"/> 决定（不是就灰掉）。
        /// AddMenuPopupItem3 的第 3 个参数是 swSelectType_e，菜单项会直接挂到该选择类型的右键菜单上，
        /// 所以不需要第三方 popup 组，也不用额外弹子菜单。
        /// </summary>
        private void CreateRouteMarkContextMenu()
        {
            int[] docTypes = new int[]
            {
                (int)swDocumentTypes_e.swDocPART,
                (int)swDocumentTypes_e.swDocASSEMBLY
            };

            int[] selTypes = new int[]
            {
                (int)swSelectType_e.swSelEDGES,
                (int)swSelectType_e.swSelFACES
            };

            foreach (int docType in docTypes)
            {
                foreach (int selType in selTypes)
                {
                    AddPopupItem(docType, selType, "标记为管路起点", "OnRouteMark(1)", "OnRouteMarkEnable",
                        "把选中的圆形边线/圆形断面/圆柱面标记为 Routing 管路起点");
                    AddPopupItem(docType, selType, "标记为管路终点", "OnRouteMark(2)", "OnRouteMarkEnable",
                        "把选中的圆形边线/圆形断面/圆柱面标记为 Routing 管路终点");
                    AddPopupItem(docType, selType, "清除线路标记", "OnRouteMark(3)", "OnRouteMarkAnyEnable",
                        "清除当前文档所有线路标记");
                    AddPopupItem(docType, selType, "查看线路标记", "OnRouteMark(4)", "OnRouteMarkAnyEnable",
                        "列出当前文档已有的线路标记");
                }
            }

            Log("线路标记右键菜单已注册，条目数=" + _popupItems.Count);
        }

        private void AddPopupItem(int docType, int selType, string text, string callback, string enable, string hint)
        {
            int id = _swApp.AddMenuPopupItem3(docType, _addinId, selType, text, callback, enable, hint, "");
            if (id != 0) _popupItems.Add(new int[] { id, docType, selType });
            Log("右键菜单项 " + text + " docType=" + docType + " selType=" + selType + " -> id=" + id);
        }

        /// <summary>卸载时按 id + 文档类型 + 选择类型成组移除，否则重新加载插件会出现重复项。</summary>
        private void RemoveRouteMarkContextMenu()
        {
            foreach (int[] item in _popupItems)
            {
                try
                {
                    _swApp.RemoveFromPopupMenu(item[0], item[1], item[2], false);
                }
                catch
                {
                    // 退出阶段失败无所谓
                }
            }
            _popupItems.Clear();
        }

        #endregion

        #region 线路标记回调（方法名必须与 CreateRouteMarkContextMenu 里的字符串一致）

        public bool OnRouteMarkEnable()
        {
            try { return Features.RouteMark.RouteMarkFeature.CanMark(_swApp); }
            catch { return false; }
        }

        public bool OnRouteMarkAnyEnable()
        {
            try { return Features.RouteMark.RouteMarkFeature.CanUse(_swApp); }
            catch { return false; }
        }

        public void OnRouteMark(int action)
        {
            try
            {
                switch (action)
                {
                    case 1: Features.RouteMark.RouteMarkFeature.MarkStart(_swApp); break;
                    case 2: Features.RouteMark.RouteMarkFeature.MarkEnd(_swApp); break;
                    case 3: Features.RouteMark.RouteMarkFeature.ClearAll(_swApp); break;
                    case 4: Features.RouteMark.RouteMarkFeature.ShowMarks(_swApp); break;
                }
            }
            catch (Exception ex)
            {
                Log("线路标记 action=" + action + " 执行失败: " + ex);
                MessageBox.Show("线路标记操作失败：" + ex.Message, AddinTitle,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        #endregion

        #region 功能回调（方法名必须与 FeatureCatalog 里的 Callback / EnableCallback 一致）

        public bool OnCopperTubeEnable()
        {
            return _swApp != null;
        }

        public void OnCopperTube()
        {
            Dispatch("CopperTube");
        }

        public bool OnHoleDimEnable()
        {
            return _swApp != null;
        }

        public void OnHoleDim()
        {
            Dispatch("HoleDim");
        }

        public bool OnHeatExchangerEnable()
        {
            return _swApp != null;
        }

        public void OnHeatExchanger()
        {
            Dispatch("HeatExchanger");
        }

        #endregion

        #region COM 注册

        [ComRegisterFunction]
        public static void RegisterFunction(Type t)
        {
            WriteAddinRegistry(true);
        }

        [ComUnregisterFunction]
        public static void UnregisterFunction(Type t)
        {
            WriteAddinRegistry(false);
        }

        /// <summary>
        /// SOLIDWORKS 通过注册表发现插件：
        ///   HKLM\SOFTWARE\SolidWorks\Addins\{GUID}      -> 插件列表里的名称与说明
        ///   HKLM\SOFTWARE\SolidWorks\AddInsStartup\{GUID} -> 是否默认加载
        /// 没有管理员权限时退回写 HKCU（同一 GUID）。
        /// </summary>
        private static void WriteAddinRegistry(bool install)
        {
            RegistryKey[] roots = { Registry.LocalMachine, Registry.CurrentUser };
            Exception last = null;
            bool anyOk = false;

            foreach (RegistryKey root in roots)
            {
                try
                {
                    if (install)
                    {
                        using (RegistryKey key = root.CreateSubKey(@"SOFTWARE\SolidWorks\Addins\{" + ClassId + "}"))
                        {
                            if (key == null) continue;
                            key.SetValue(null, 1, RegistryValueKind.DWord);
                            key.SetValue("Description", AddinDescription, RegistryValueKind.String);
                            key.SetValue("Title", AddinTitle, RegistryValueKind.String);
                        }

                        using (RegistryKey key = root.CreateSubKey(@"SOFTWARE\SolidWorks\AddInsStartup\{" + ClassId + "}"))
                        {
                            if (key == null) continue;
                            key.SetValue(null, 1, RegistryValueKind.DWord);
                        }
                    }
                    else
                    {
                        root.DeleteSubKeyTree(@"SOFTWARE\SolidWorks\Addins\{" + ClassId + "}", false);
                        root.DeleteSubKeyTree(@"SOFTWARE\SolidWorks\AddInsStartup\{" + ClassId + "}", false);
                    }

                    anyOk = true;
                }
                catch (Exception ex)
                {
                    last = ex;
                }
            }

            if (install && !anyOk)
            {
                throw new InvalidOperationException(
                    "写入 SOLIDWORKS 注册表失败，请用管理员身份运行 register.bat。", last);
            }
        }

        #endregion
    }
}
