using System;
using SolidWorks.Interop.sldworks;

namespace CoolTools
{
    /// <summary>
    /// 功能区里的一个功能（一个按钮）。
    /// 新增功能的三步：
    ///   1. 在 Features\&lt;功能名&gt;\ 下写实现，并暴露一个 Show(ISldWorks) / Run 入口；
    ///   2. 在 FeatureCatalog.All 里加一条（Title / Tooltip / Callback / Run）；
    ///   3. 在 SwAddin 上加一个与 Callback 同名的 public 方法，转交给 Dispatch("Key")。
    /// 数组顺序即功能区里按钮的顺序，第一条就是默认第一个按钮。
    /// </summary>
    public sealed class AddinFeature
    {
        /// <summary>功能唯一标识，用于日志与分发，改它不会影响 SOLIDWORKS 侧的注册。</summary>
        public string Key;

        /// <summary>按钮文字。</summary>
        public string Title;

        /// <summary>按钮 tooltip 标题。</summary>
        public string Tooltip;

        /// <summary>按钮 tooltip 正文。</summary>
        public string Description;

        /// <summary>SOLIDWORKS 点击按钮时回调的方法名（必须是 SwAddin 上的 public 方法）。</summary>
        public string Callback;

        /// <summary>按钮启用状态回调查询的方法名（返回 bool）。</summary>
        public string EnableCallback;

        /// <summary>实际执行体。</summary>
        public Action<ISldWorks> Run;

        /// <summary>插件卸载时的清理动作，可为 null。</summary>
        public Action Cleanup;
    }

    /// <summary>功能目录：插件加载时按顺序在这里生成按钮。</summary>
    public static class FeatureCatalog
    {
        public static readonly AddinFeature[] All =
        {
            new AddinFeature
            {
                Key = "CopperTube",
                Title = "生成铜管件",
                Tooltip = "生成铜管件",
                Description = "按点位 + 圆角半径 + 外径/壁厚生成铜管件",
                Callback = "OnCopperTube",
                EnableCallback = "OnCopperTubeEnable",
                Run = app => Features.CopperTube.CopperTubeFeature.Show(app),
                Cleanup = Features.CopperTube.CopperTubeFeature.CloseForm
            }
        };
    }
}
