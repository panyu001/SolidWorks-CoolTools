using System;
using System.Collections.Generic;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SwAttribute = SolidWorks.Interop.sldworks.Attribute;

namespace CoolTools.Features.RouteMark
{
    /// <summary>
    /// 线路标记的存取层，零件和装配体共用一套：
    ///   1. 标记写进挂在实体（边线/面）上的 Attribute，随实体走，重建不丢；
    ///   2. 装配体里实体属于某个组件，Attribute 用 IAttributeDef.ICreateInstance4 挂到“文档 + 组件 + 实体”上；
    ///   3. Attribute 里存的是**组件局部坐标**，读回时用组件当前的 Transform2 换算成装配体坐标，
    ///      所以组件被挪动/转动后，标记点会跟着走，不会停在旧位置；
    ///   4. 读回靠遍历实体找 Attribute，不依赖会失效的持久 ID；
    ///   5. 额外在文档里画 3D 草图点，作为看得见的标记。
    /// </summary>
    internal static class RouteMarkStore
    {
        /// <summary>Attribute 定义名，同一个 SolidWorks 会话里只注册一次。</summary>
        private const string AttributeName = "CoolTools_RouteMark";

        /// <summary>可视化标记用的 3D 草图特征名，统一用这个前缀便于重画前先删掉。</summary>
        internal const string MarkerSketchName = "CoolTools_线路标记";

        private const string PKind = "Kind";
        private const string PEntity = "EntityKind";
        private const string PShape = "Shape";
        private const string PComp = "Comp";
        private const string PCx = "Cx";
        private const string PCy = "Cy";
        private const string PCz = "Cz";
        private const string PAx = "Ax";
        private const string PAy = "Ay";
        private const string PAz = "Az";
        private const string PRadius = "Radius";

        private static AttributeDef _def;
        private static MathUtility _mathUtil;

        /// <summary>一个实体 + 它所属的组件（零件里 Component 为 null）。</summary>
        internal sealed class EntityRef
        {
            internal Entity Entity;
            internal Component2 Component;
            internal string ComponentName;
        }

        #region Attribute 定义

        internal static AttributeDef EnsureDefinition(ISldWorks swApp)
        {
            if (_def != null) return _def;
            if (swApp == null) return null;

            AttributeDef def = swApp.DefineAttribute(AttributeName) as AttributeDef;
            if (def == null) return null;

            int strType = (int)swParamType_e.swParamTypeString;
            int dblType = (int)swParamType_e.swParamTypeDouble;

            def.AddParameter(PKind, strType, 0, 0);
            def.AddParameter(PEntity, strType, 0, 0);
            def.AddParameter(PShape, strType, 0, 0);
            def.AddParameter(PComp, strType, 0, 0);
            def.AddParameter(PCx, dblType, 0, 0);
            def.AddParameter(PCy, dblType, 0, 0);
            def.AddParameter(PCz, dblType, 0, 0);
            def.AddParameter(PAx, dblType, 0, 0);
            def.AddParameter(PAy, dblType, 0, 0);
            def.AddParameter(PAz, dblType, 0, 0);
            def.AddParameter(PRadius, dblType, 0, 0);
            def.Register();

            _def = def;
            return _def;
        }

        #endregion

        #region 选中几何 → 圆参数（组件局部坐标）

        /// <summary>
        /// 从当前选中的实体提取几何，返回的是**实体所在组件的局部坐标**：
        ///   圆形边线 / 圆形面 → Shape=Circle，圆心 + 轴向 + 半径；
        ///   圆柱面           → Shape=Cylinder，轴线上一点 + 轴向 + 半径。
        /// </summary>
        internal static bool TryGetGeometry(object entity, int selType, out RouteMark geo)
        {
            geo = null;
            if (entity == null) return false;

            if (selType == (int)swSelectType_e.swSelEDGES)
            {
                Edge edge = entity as Edge;
                if (edge == null) return false;
                return TryFillFromEdge(edge, RouteMarkEntityKind.Edge, out geo);
            }

            if (selType == (int)swSelectType_e.swSelFACES)
            {
                Face2 face = entity as Face2;
                if (face == null) return false;

                // 圆柱面：直接取轴线与半径，比从端部圆边线推更准
                Surface surface = face.GetSurface() as Surface;
                if (surface != null && surface.IsCylinder())
                {
                    double[] cp = surface.CylinderParams as double[];
                    if (cp != null && cp.Length >= 7)
                    {
                        geo = BuildFromParams(cp, RouteMarkEntityKind.Face, RouteMarkShape.Cylinder);
                        if (geo != null) return true;
                    }
                }

                // 圆形端面（法兰端面、管口断面）：边界里必有圆边线，取第一条能解析的
                object[] edges = face.GetEdges() as object[];
                if (edges == null) return false;

                foreach (object item in edges)
                {
                    Edge edge = item as Edge;
                    if (edge == null) continue;
                    if (TryFillFromEdge(edge, RouteMarkEntityKind.Face, out geo)) return true;
                }
                return false;
            }

            return false;
        }

        private static bool TryFillFromEdge(Edge edge, RouteMarkEntityKind entityKind, out RouteMark geo)
        {
            geo = null;

            Curve curve = edge.GetCurve() as Curve;
            if (curve == null || !curve.IsCircle()) return false;

            double[] p = curve.CircleParams as double[];
            if (p == null || p.Length < 7) return false;

            geo = BuildFromParams(p, entityKind, RouteMarkShape.Circle);
            return geo != null;
        }

        /// <summary>
        /// 解析 CircleParams / CylinderParams：官方顺序是 圆心/轴线上点(0-2)、轴向(3-5)、半径(6)。
        /// 个别版本顺序不同，这里做兜底并把轴向归一化，避免记下错的轴。
        /// </summary>
        private static RouteMark BuildFromParams(double[] p, RouteMarkEntityKind entityKind, RouteMarkShape shape)
        {
            double[] center = new double[] { p[0], p[1], p[2] };
            double[] axis = new double[] { p[3], p[4], p[5] };
            double radius = p[6];

            if (radius <= 0.0 && p.Length >= 7)
            {
                radius = p[3];
                axis = new double[] { p[4], p[5], p[6] };
            }
            if (radius <= 0.0) return null;

            double len = Math.Sqrt(axis[0] * axis[0] + axis[1] * axis[1] + axis[2] * axis[2]);
            if (len < 1e-9) return null;

            return new RouteMark
            {
                EntityKind = entityKind,
                Shape = shape,
                Cx = center[0],
                Cy = center[1],
                Cz = center[2],
                Ax = axis[0] / len,
                Ay = axis[1] / len,
                Az = axis[2] / len,
                Radius = radius
            };
        }

        #endregion

        #region 写入 / 读回 / 清除

        /// <summary>
        /// 把标记写到实体上。同一实体已有标记时原地更新，不会叠出第二个 Attribute。
        /// 装配体里必须传所属组件，Attribute 才会挂在“组件里的那个面/边线”上。
        /// </summary>
        internal static bool WriteMark(ISldWorks swApp, ModelDoc2 doc, Component2 component, object entity, RouteMark mark)
        {
            if (doc == null || entity == null || mark == null) return false;

            AttributeDef def = EnsureDefinition(swApp);
            if (def == null) return false;

            Entity ent = entity as Entity;
            if (ent == null) return false;

            SwAttribute att = ent.FindAttribute(def, 0) as SwAttribute;
            if (att == null)
            {
                if (component != null)
                {
                    // OwnerDoc, OwnerComp, OwnerEntity, NameIn, Options, ConfigurationOption
                    att = def.ICreateInstance4(doc, component, ent, AttributeName, 0, 0);
                }
                else
                {
                    att = def.CreateInstance4(doc, entity, AttributeName, 0, 0) as SwAttribute;
                }
            }
            if (att == null) return false;

            SetString(att, PKind, mark.Kind == RouteMarkKind.Start ? "Start" : "End");
            SetString(att, PEntity, mark.EntityKind == RouteMarkEntityKind.Edge ? "Edge" : "Face");
            SetString(att, PShape, mark.Shape == RouteMarkShape.Cylinder ? "Cylinder" : "Circle");
            SetString(att, PComp, mark.ComponentName);
            SetDouble(att, PCx, mark.Cx);
            SetDouble(att, PCy, mark.Cy);
            SetDouble(att, PCz, mark.Cz);
            SetDouble(att, PAx, mark.Ax);
            SetDouble(att, PAy, mark.Ay);
            SetDouble(att, PAz, mark.Az);
            SetDouble(att, PRadius, mark.Radius);
            return true;
        }

        /// <summary>
        /// 读回全部有效标记，坐标已换算到当前文档（装配体）坐标系，起点在前。
        /// </summary>
        internal static List<RouteMark> ReadAll(ISldWorks swApp, ModelDoc2 doc)
        {
            List<RouteMark> marks = new List<RouteMark>();
            if (doc == null) return marks;

            AttributeDef def = EnsureDefinition(swApp);
            if (def == null) return marks;

            foreach (EntityRef entityRef in GetAllEntities(doc))
            {
                SwAttribute att = entityRef.Entity.FindAttribute(def, 0) as SwAttribute;
                if (att == null) continue;

                RouteMark mark = ReadFromAttribute(att);
                if (mark == null) continue;

                // 组件可能被改过名，以当前遍历到的组件名为准
                if (!string.IsNullOrEmpty(entityRef.ComponentName)) mark.ComponentName = entityRef.ComponentName;
                if (entityRef.Component != null) ToDocumentSpace(swApp, entityRef.Component, mark);

                if (mark.IsValid) marks.Add(mark);
            }

            marks.Sort(delegate (RouteMark a, RouteMark b) { return a.Kind.CompareTo(b.Kind); });
            return marks;
        }

        /// <summary>
        /// 清除所有标记。Attribute 本身不删（没有稳定的删除接口），
        /// 只把 Kind 置空，读回时会被过滤掉。
        /// </summary>
        internal static int ClearAll(ISldWorks swApp, ModelDoc2 doc)
        {
            if (doc == null) return 0;

            AttributeDef def = EnsureDefinition(swApp);
            if (def == null) return 0;

            int count = 0;
            foreach (EntityRef entityRef in GetAllEntities(doc))
            {
                SwAttribute att = entityRef.Entity.FindAttribute(def, 0) as SwAttribute;
                if (att == null) continue;
                if (string.IsNullOrEmpty(ReadString(att, PKind))) continue;
                SetString(att, PKind, string.Empty);
                count++;
            }
            return count;
        }

        private static RouteMark ReadFromAttribute(SwAttribute att)
        {
            string kind = ReadString(att, PKind);
            if (string.IsNullOrEmpty(kind)) return null;

            RouteMark mark = new RouteMark();
            mark.Kind = string.Equals(kind, "Start", StringComparison.OrdinalIgnoreCase)
                ? RouteMarkKind.Start : RouteMarkKind.End;
            mark.EntityKind = string.Equals(ReadString(att, PEntity), "Face", StringComparison.OrdinalIgnoreCase)
                ? RouteMarkEntityKind.Face : RouteMarkEntityKind.Edge;
            mark.Shape = string.Equals(ReadString(att, PShape), "Cylinder", StringComparison.OrdinalIgnoreCase)
                ? RouteMarkShape.Cylinder : RouteMarkShape.Circle;
            mark.ComponentName = ReadString(att, PComp);
            mark.Cx = ReadDouble(att, PCx);
            mark.Cy = ReadDouble(att, PCy);
            mark.Cz = ReadDouble(att, PCz);
            mark.Ax = ReadDouble(att, PAx);
            mark.Ay = ReadDouble(att, PAy);
            mark.Az = ReadDouble(att, PAz);
            mark.Radius = ReadDouble(att, PRadius);
            return mark;
        }

        private static void SetString(SwAttribute att, string name, string value)
        {
            Parameter p = att.GetParameter(name) as Parameter;
            if (p != null) p.SetStringValue(value);
        }

        private static void SetDouble(SwAttribute att, string name, double value)
        {
            Parameter p = att.GetParameter(name) as Parameter;
            if (p != null) p.SetDoubleValue(value);
        }

        private static string ReadString(SwAttribute att, string name)
        {
            Parameter p = att.GetParameter(name) as Parameter;
            return p == null ? null : p.GetStringValue();
        }

        private static double ReadDouble(SwAttribute att, string name)
        {
            Parameter p = att.GetParameter(name) as Parameter;
            return p == null ? 0.0 : p.GetDoubleValue();
        }

        #endregion

        #region 坐标换算（组件局部 → 文档）

        private static void ToDocumentSpace(ISldWorks swApp, Component2 component, RouteMark mark)
        {
            MathTransform xform = component.Transform2 as MathTransform;
            if (xform == null) return;

            double[] point = TransformPoint(swApp, xform, mark.Cx, mark.Cy, mark.Cz);
            if (point != null)
            {
                mark.Cx = point[0];
                mark.Cy = point[1];
                mark.Cz = point[2];
            }

            double[] vector = TransformVector(swApp, xform, mark.Ax, mark.Ay, mark.Az);
            if (vector != null)
            {
                mark.Ax = vector[0];
                mark.Ay = vector[1];
                mark.Az = vector[2];
            }
        }

        private static MathUtility GetMathUtility(ISldWorks swApp)
        {
            if (_mathUtil != null) return _mathUtil;
            if (swApp == null) return null;
            _mathUtil = swApp.GetMathUtility() as MathUtility;
            return _mathUtil;
        }

        private static double[] TransformPoint(ISldWorks swApp, MathTransform xform, double x, double y, double z)
        {
            MathUtility mu = GetMathUtility(swApp);
            if (mu == null) return null;

            MathPoint point = mu.CreatePoint(new double[] { x, y, z }) as MathPoint;
            if (point == null) return null;

            MathPoint moved = point.MultiplyTransform(xform) as MathPoint;
            if (moved == null) return null;

            return moved.ArrayData as double[];
        }

        private static double[] TransformVector(ISldWorks swApp, MathTransform xform, double x, double y, double z)
        {
            MathUtility mu = GetMathUtility(swApp);
            if (mu == null) return null;

            MathVector vector = mu.CreateVector(new double[] { x, y, z }) as MathVector;
            if (vector == null) return null;

            MathVector moved = vector.MultiplyTransform(xform) as MathVector;
            if (moved == null) return null;

            double[] data = moved.ArrayData as double[];
            if (data == null || data.Length < 3) return null;

            double len = Math.Sqrt(data[0] * data[0] + data[1] * data[1] + data[2] * data[2]);
            if (len < 1e-9) return null;

            return new double[] { data[0] / len, data[1] / len, data[2] / len };
        }

        #endregion

        #region 实体遍历（零件 / 装配体）

        /// <summary>
        /// 零件：遍历所有实体面与边线。
        /// 装配体：遍历所有组件的所有实体面与边线，并带上所属组件。
        /// </summary>
        internal static List<EntityRef> GetAllEntities(ModelDoc2 doc)
        {
            List<EntityRef> list = new List<EntityRef>();
            if (doc == null) return list;

            PartDoc part = doc as PartDoc;
            if (part != null)
            {
                object[] bodies = part.GetBodies2((int)swBodyType_e.swSolidBody, false) as object[];
                AddEntities(bodies, null, null, list);
                return list;
            }

            AssemblyDoc assembly = doc as AssemblyDoc;
            if (assembly == null) return list;

            object[] components = assembly.GetComponents(false) as object[];
            if (components == null) return list;

            foreach (object item in components)
            {
                Component2 component = item as Component2;
                if (component == null) continue;

                object[] bodies = null;
                try { bodies = component.GetBodies2((int)swBodyType_e.swSolidBody) as object[]; }
                catch { bodies = null; }
                if (bodies == null) continue;

                string componentName = null;
                try { componentName = component.Name2; }
                catch { componentName = null; }

                AddEntities(bodies, component, componentName, list);
            }

            return list;
        }

        private static void AddEntities(object[] bodies, Component2 component, string componentName, List<EntityRef> list)
        {
            if (bodies == null) return;

            foreach (object item in bodies)
            {
                Body2 body = item as Body2;
                if (body == null) continue;

                object[] faces = body.GetFaces() as object[];
                if (faces != null)
                {
                    foreach (object f in faces)
                    {
                        Entity entity = f as Entity;
                        if (entity != null) list.Add(new EntityRef { Entity = entity, Component = component, ComponentName = componentName });
                    }
                }

                object[] edges = body.GetEdges() as object[];
                if (edges != null)
                {
                    foreach (object g in edges)
                    {
                        Entity entity = g as Entity;
                        if (entity != null) list.Add(new EntityRef { Entity = entity, Component = component, ComponentName = componentName });
                    }
                }
            }
        }

        #endregion

        #region 3D 草图点可视化

        /// <summary>
        /// 按当前标记重画可视化点：先删掉旧的标记草图，再把所有点画成一个 3D 草图点。
        /// 零件里画在零件上，装配体里画在装配体上（坐标已是装配体坐标）。
        /// </summary>
        internal static void RebuildMarkers(ModelDoc2 doc, List<RouteMark> marks)
        {
            if (doc == null) return;

            DeleteMarkerSketches(doc);

            if (marks == null || marks.Count == 0)
            {
                doc.EditRebuild3();
                return;
            }

            try
            {
                // 带着选中项进草图会被当成“转换实体引用”，先清空选择
                doc.ClearSelection2(true);

                SketchManager sketchMgr = doc.SketchManager;
                sketchMgr.Insert3DSketch(true);
                sketchMgr.AddToDB = true;
                foreach (RouteMark mark in marks)
                {
                    sketchMgr.CreatePoint(mark.Cx, mark.Cy, mark.Cz);
                }
                sketchMgr.AddToDB = false;
                sketchMgr.Insert3DSketch(true);

                Feature last = doc.Extension.GetLastFeatureAdded();
                if (last != null)
                {
                    try { last.Name = MarkerSketchName; }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                SwAddin.Log("画线路标记点失败: " + ex.Message);
            }
        }

        private static void DeleteMarkerSketches(ModelDoc2 doc)
        {
            List<Feature> targets = new List<Feature>();

            Feature feat = doc.FirstFeature() as Feature;
            while (feat != null)
            {
                if (string.Equals(feat.Name, MarkerSketchName, StringComparison.Ordinal))
                {
                    targets.Add(feat);
                }
                feat = feat.GetNextFeature() as Feature;
            }
            if (targets.Count == 0) return;

            doc.ClearSelection2(true);
            foreach (Feature target in targets)
            {
                try { target.Select2(false, 0); } catch { }
            }
            try { doc.Extension.DeleteSelection2(0); }
            catch (Exception ex) { SwAddin.Log("删除旧标记草图失败: " + ex.Message); }
        }

        #endregion
    }
}
