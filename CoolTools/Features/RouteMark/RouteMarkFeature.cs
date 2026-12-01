using System;
using System.Collections.Generic;
using System.Text;
using System.Windows.Forms;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace CoolTools.Features.RouteMark
{
    /// <summary>
    /// 功能「线路标记」的入口：右键把圆形边线 / 圆形断面 / 圆柱面标记为管路起点或终点。
    /// 零件和装配体都支持；装配体里标记挂在组件的实体上，坐标按组件位置实时换算。
    ///
    /// 其它功能要取标记的端点，调 <see cref="GetMarks"/> 即可（起点在前、终点在后）。
    /// </summary>
    public static class RouteMarkFeature
    {
        #region 供右键菜单调用的动作

        /// <summary>右键菜单项的启用判断：当前是否选中了一个圆形边线 / 圆形面 / 圆柱面。</summary>
        public static bool CanMark(ISldWorks swApp)
        {
            RouteMark geo;
            object entity;
            Component2 component;
            return TryGetSelectionGeometry(swApp, out geo, out entity, out component);
        }

        /// <summary>「清除标记」「查看标记」的启用判断：只要有打开的零件或装配体就行。</summary>
        public static bool CanUse(ISldWorks swApp)
        {
            return GetActiveModel(swApp) != null;
        }

        public static void MarkStart(ISldWorks swApp)
        {
            Mark(swApp, RouteMarkKind.Start);
        }

        public static void MarkEnd(ISldWorks swApp)
        {
            Mark(swApp, RouteMarkKind.End);
        }

        /// <summary>清除当前文档的全部线路标记（装配体里会清所有组件的），并删掉可视化草图。</summary>
        public static void ClearAll(ISldWorks swApp)
        {
            ModelDoc2 doc = GetActiveModel(swApp);
            if (doc == null)
            {
                Warn("请先打开一个零件或装配体。");
                return;
            }

            int count = RouteMarkStore.ClearAll(swApp, doc);
            RouteMarkStore.RebuildMarkers(doc, new List<RouteMark>());
            SwAddin.Log("清除线路标记: " + count + " 个");
        }

        /// <summary>列出当前文档已有的标记，便于确认标记是否生效。</summary>
        public static void ShowMarks(ISldWorks swApp)
        {
            ModelDoc2 doc = GetActiveModel(swApp);
            if (doc == null)
            {
                Warn("请先打开一个零件或装配体。");
                return;
            }

            List<RouteMark> marks = RouteMarkStore.ReadAll(swApp, doc);
            StringBuilder sb = new StringBuilder();
            if (marks.Count == 0)
            {
                sb.AppendLine("当前文档没有线路标记。");
                sb.AppendLine();
                sb.AppendLine("选中一个圆边线 / 圆断面 / 圆柱面，右键 →「标记为管路起点」或「标记为管路终点」。");
            }
            else
            {
                sb.AppendLine("当前文档共 " + marks.Count + " 个线路标记（坐标为当前文档坐标系，单位 mm）：");
                sb.AppendLine();
                for (int i = 0; i < marks.Count; i++)
                {
                    sb.AppendLine((i + 1) + ". " + marks[i]);
                }
            }

            MessageBox.Show(sb.ToString(), "Cool Tools · 线路标记",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        #endregion

        #region 给其它功能用的读接口

        /// <summary>
        /// 读回当前文档所有线路标记：起点在前、终点在后，几何已换算到当前文档坐标（米）。
        /// 「生成铜管件」等后续功能用它取管路端点，不要自己去解析 Attribute。
        /// </summary>
        public static List<RouteMark> GetMarks(ISldWorks swApp)
        {
            ModelDoc2 doc = GetActiveModel(swApp);
            if (doc == null) return new List<RouteMark>();
            return RouteMarkStore.ReadAll(swApp, doc);
        }

        /// <summary>只取其中一个类型的标记（起点或终点）。</summary>
        public static List<RouteMark> GetMarks(ISldWorks swApp, RouteMarkKind kind)
        {
            List<RouteMark> all = GetMarks(swApp);
            List<RouteMark> picked = new List<RouteMark>();
            foreach (RouteMark mark in all)
            {
                if (mark.Kind == kind) picked.Add(mark);
            }
            return picked;
        }

        #endregion

        #region 内部实现

        private static void Mark(ISldWorks swApp, RouteMarkKind kind)
        {
            ModelDoc2 doc = GetActiveModel(swApp);
            if (doc == null)
            {
                Warn("请先打开一个零件或装配体。");
                return;
            }

            RouteMark geo;
            object entity;
            Component2 component;
            if (!TryGetSelectionGeometry(swApp, out geo, out entity, out component))
            {
                Warn("请先选中一个圆形边线、圆形断面，或圆柱面。\r\n\r\n" +
                     "提示：装配体里请选中组件上的面/边线，而不是整个组件。");
                return;
            }

            geo.Kind = kind;
            geo.ComponentName = GetComponentName(component);

            if (!RouteMarkStore.WriteMark(swApp, doc, component, entity, geo))
            {
                Warn("写入标记失败：创建 Attribute 未成功。\r\n\r\n" +
                     "请确认文档不是只读；装配体里还要确认该组件不是轻化/压缩状态。");
                return;
            }

            List<RouteMark> marks = RouteMarkStore.ReadAll(swApp, doc);
            RouteMarkStore.RebuildMarkers(doc, marks);

            SwAddin.Log("线路标记写入成功: " + geo);
        }

        private static bool TryGetSelectionGeometry(ISldWorks swApp, out RouteMark geo, out object entity, out Component2 component)
        {
            geo = null;
            entity = null;
            component = null;

            ModelDoc2 doc = GetActiveModel(swApp);
            if (doc == null) return false;

            SelectionMgr sel = doc.SelectionManager as SelectionMgr;
            if (sel == null) return false;

            // 只处理单选：多选时不知道该以哪个圆的圆心为准
            if (sel.GetSelectedObjectCount2(-1) != 1) return false;

            int selType = sel.GetSelectedObjectType3(1, -1);
            object obj = sel.GetSelectedObject6(1, -1);
            if (obj == null) return false;

            if (!RouteMarkStore.TryGetGeometry(obj, selType, out geo)) return false;

            entity = obj;
            component = sel.GetSelectedObjectsComponent4(1, -1) as Component2;
            return true;
        }

        private static ModelDoc2 GetActiveModel(ISldWorks swApp)
        {
            if (swApp == null) return null;
            ModelDoc2 doc = swApp.ActiveDoc as ModelDoc2;
            if (doc == null) return null;

            int type = doc.GetType();
            if (type != (int)swDocumentTypes_e.swDocPART &&
                type != (int)swDocumentTypes_e.swDocASSEMBLY) return null;
            return doc;
        }

        private static string GetComponentName(Component2 component)
        {
            if (component == null) return string.Empty;
            try { return component.Name2; }
            catch { return string.Empty; }
        }

        private static void Warn(string message)
        {
            MessageBox.Show(message, "Cool Tools · 线路标记",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        #endregion
    }
}
