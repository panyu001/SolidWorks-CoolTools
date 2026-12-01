using System;
using System.Windows.Forms;
using SolidWorks.Interop.sldworks;

namespace CoolTools.Features.HoleDim
{
    /// <summary>
    /// 功能「孔位尺寸链」的入口与窗体生命周期。
    /// 用当前正在编辑的草图里的圆孔/圆环，自动生成以最左下孔为基准的链式草图尺寸。
    /// </summary>
    public static class HoleDimFeature
    {
        private static HoleDimForm _form;

        public static void Show(ISldWorks swApp)
        {
            CloseForm();

            if (swApp == null)
            {
                MessageBox.Show("没有连接到 SOLIDWORKS。", "Cool Tools",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _form = new HoleDimForm(swApp);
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
