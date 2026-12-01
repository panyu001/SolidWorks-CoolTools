using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SolidWorks.Interop.swpublished;

namespace CopperTubeAddIn
{
    /// <summary>
    /// SOLIDWORKS 插件入口。COM 可见，regasm 注册后由 SOLIDWORKS 通过 ISwAddin 加载。
    /// </summary>
    [Guid(ClassId)]
    [ComVisible(true)]
    [ProgId("CopperTubeAddIn.SwAddin")]
    // SetAddinCallbackInfo2 要求回调对象能转为 IDispatch（按方法名回调 OnGenerate）。
    // 实测 ClassInterface(None) 即使加 ComDefaultInterface 也拿不到 IDispatch，必须用 AutoDispatch。
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    public class SwAddin : ISwAddin
    {
        // 插件唯一 GUID：固定不要改，改了需要在 SOLIDWORKS 里重新勾选插件
        public const string ClassId = "2C9B7E14-5A3D-4F86-9C21-7D4E8B1A6F30";

        private const string AddinTitle = "铜管件生成器";
        private const string AddinDescription = "按点位 + 圆角半径 + 外径/壁厚生成铜管件";
        private const int CommandGroupId = 21315;

        private ISldWorks _swApp;
        private int _addinId;
        private ICommandManager _cmdMgr;
        private ICommandGroup _cmdGroup;
        private CopperTubeForm _form;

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
                Log("步骤3: 命令组创建成功");
                return true;
            }
            catch (Exception ex)
            {
                Log("加载失败: " + ex);
                MessageBox.Show("铜管件生成器加载失败：" + ex.Message, AddinTitle,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        private static void Log(string message)
        {
            try
            {
                string path = Path.Combine(Path.GetTempPath(), "CopperTubeAddIn_load.log");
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
                if (_form != null)
                {
                    _form.Close();
                    _form.Dispose();
                    _form = null;
                }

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
                "输入点位与管路参数，一键生成铜管件", -1, true, ref errors);
            Log("步骤3b: CreateCommandGroup2 ok=" + (_cmdGroup != null) + ", errors=" + errors);

            int itemId = _cmdGroup.AddCommandItem2("生成铜管件", -1, "生成铜管件", "按点位生成铜管件", 0,
                "OnGenerate", "OnGenerateEnable", 0,
                (int)swCommandItemType_e.swMenuItem | (int)swCommandItemType_e.swToolbarItem);
            Log("步骤3c: AddCommandItem2 itemId=" + itemId);

            _cmdGroup.HasToolbar = true;
            _cmdGroup.HasMenu = true;
            _cmdGroup.Activate();
            Log("步骤3d: Activate ok");

            // 旧式菜单/工具栏在 SOLIDWORKS 2025 默认功能区里不显示，
            // 必须显式创建 CommandManager 选项卡和按钮。
            int[] cmdIds = new int[] { _cmdGroup.CommandID[0] };
            int[] textStyles = new int[] { (int)swCommandTabButtonTextDisplay_e.swCommandTabButton_TextBelow };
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

        /// <summary>菜单/工具栏按钮的启用状态回调（由 SOLIDWORKS 按名称调用）。</summary>
        public bool OnGenerateEnable()
        {
            return _swApp != null;
        }

        /// <summary>菜单/工具栏按钮的点击回调（由 SOLIDWORKS 按名称调用）。</summary>
        public void OnGenerate()
        {
            try
            {
                // 每次打开都新建窗体，点位与参数恢复默认值，不保留上次填写内容
                if (_form != null)
                {
                    _form.Close();
                    _form.Dispose();
                    _form = null;
                }

                _form = new CopperTubeForm(_swApp);
                _form.Show();
                _form.BringToFront();
                _form.Activate();
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开界面失败：" + ex.Message, AddinTitle,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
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
