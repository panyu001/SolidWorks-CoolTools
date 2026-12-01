using System;
using System.Windows.Forms;
using SolidWorks.Interop.sldworks;

namespace CoolTools.Features.CopperTube
{
    /// <summary>
    /// 功能「生成铜管件」的入口与窗体生命周期。
    /// 每次打开都新建窗体，点位与参数恢复默认值，不保留上次填写内容。
    /// </summary>
    public static class CopperTubeFeature
    {
        private static CopperTubeForm _form;

        public static void Show(ISldWorks swApp)
        {
            CloseForm();

            if (swApp == null)
            {
                MessageBox.Show("没有连接到 SOLIDWORKS。", "Cool Tools",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _form = new CopperTubeForm(swApp);
            _form.Show();
            _form.BringToFront();
            _form.Activate();
        }

        /// <summary>关闭并释放窗体，插件卸载或重复打开时调用。</summary>
        public static void CloseForm()
        {
            if (_form == null) return;
            try
            {
                _form.Close();
                _form.Dispose();
            }
            catch
            {
                // 关闭失败不影响卸载
            }
            _form = null;
        }
    }
}
