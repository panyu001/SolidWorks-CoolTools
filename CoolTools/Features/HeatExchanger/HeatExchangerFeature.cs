using System;
using System.Windows.Forms;
using SolidWorks.Interop.sldworks;

namespace CoolTools.Features.HeatExchanger
{
    /// <summary>
    /// 功能「参数化换热器」的入口与窗体生命周期。
    /// 设定排数 / 管间距 / 排间距 / 片距等参数后，生成简化的翅片管式换热器。
    /// </summary>
    public static class HeatExchangerFeature
    {
        private static HeatExchangerForm _form;

        public static void Show(ISldWorks swApp)
        {
            CloseForm();

            if (swApp == null)
            {
                MessageBox.Show("没有连接到 SOLIDWORKS。", "Cool Tools",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _form = new HeatExchangerForm(swApp);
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
