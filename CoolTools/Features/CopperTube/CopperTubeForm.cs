using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using SolidWorks.Interop.sldworks;

namespace CoolTools.Features.CopperTube
{
    internal sealed class CopperTubeForm : Form
    {
        private readonly ISldWorks _swApp;

        private DataGridView _grid;
        private NumericUpDown _numBendRadius;
        private NumericUpDown _numOuterDiameter;
        private NumericUpDown _numWallThickness;
        private TextBox _log;
        private Button _btnGenerate;
        private IModelDoc2 _targetModel;
        private string _lastPrecheck;

        public CopperTubeForm(ISldWorks swApp)
        {
            _swApp = swApp;
            InitializeUi();
            ResetPoints();
            InitializeTarget();
        }

        #region 界面

        private void InitializeUi()
        {
            Text = "Cool Tools - 生成铜管件";
            Width = 640;
            Height = 720;
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = false;
            ShowIcon = false;
            Font = new Font("Microsoft YaHei UI", 9F);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 5,
                Padding = new Padding(10)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 190));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 160));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var hint = new Label
            {
                AutoSize = true,
                Margin = new Padding(3, 3, 3, 8),
                ForeColor = Color.FromArgb(60, 60, 60),
                Text = "点位单位 mm。第 1 点固定为 (0, 0, 0)；其余填各点相对上一点的偏移量。\r\n" +
                       "弯曲半径指管路中心线的圆角半径。"
            };
            root.Controls.Add(hint, 0, 0);

            root.Controls.Add(BuildGrid(), 0, 1);
            root.Controls.Add(BuildButtons(), 0, 2);
            root.Controls.Add(BuildParameters(), 0, 3);

            _log = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 9F),
                BackColor = Color.White,
                WordWrap = true
            };
            root.Controls.Add(_log, 0, 4);

            Controls.Add(root);
        }

        private Control BuildGrid()
        {
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode = DataGridViewSelectionMode.CellSelect,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                EditMode = DataGridViewEditMode.EditOnEnter
            };

            _grid.Columns.Add(MakeColumn("序号", 40, true));
            _grid.Columns.Add(MakeColumn("X", 100, false));
            _grid.Columns.Add(MakeColumn("Y", 100, false));
            _grid.Columns.Add(MakeColumn("Z", 100, false));

            // 第 1 点固定为原点，不允许编辑
            _grid.CellBeginEdit += delegate(object sender, DataGridViewCellCancelEventArgs e)
            {
                if (e.RowIndex == 0) e.Cancel = true;
            };

            // 每次点位改动后后台立即预检圆角是否可行
            _grid.CellValueChanged += delegate { RefreshPrecheck(); };

            return _grid;
        }

        private static DataGridViewTextBoxColumn MakeColumn(string header, int fillWeight, bool readOnly)
        {
            return new DataGridViewTextBoxColumn
            {
                HeaderText = header,
                FillWeight = fillWeight,
                ReadOnly = readOnly,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter }
            };
        }

        private Control BuildButtons()
        {
            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0, 6, 0, 0)
            };

            var btnAdd = new Button { Text = "＋ 添加点位", AutoSize = true };
            var btnRemove = new Button { Text = "－ 删除末行", AutoSize = true };
            var btnReset = new Button { Text = "恢复默认三点", AutoSize = true };
            var btnRecognize = new Button { Text = "识别当前零件", AutoSize = true };

            btnAdd.Click += delegate
            {
                _grid.EndEdit();
                int index = _grid.Rows.Count + 1;
                _grid.Rows.Add(index.ToString(CultureInfo.InvariantCulture), "0", "0", "0");
                Renumber();
                _grid.CurrentCell = _grid.Rows[_grid.Rows.Count - 1].Cells[1];
                _grid.BeginEdit(true);
            };

            btnRemove.Click += delegate
            {
                _grid.EndEdit();
                if (_grid.Rows.Count <= 2)
                {
                    AppendLog("至少保留 2 个点位。");
                    return;
                }
                _grid.Rows.RemoveAt(_grid.Rows.Count - 1);
                Renumber();
            };

            btnReset.Click += delegate { ResetPoints(); };

            btnRecognize.Click += delegate
            {
                try
                {
                    RecognizedTube rec = new SketchRecognizer().Recognize(_swApp);
                    AppendLog(rec.Log.ToString());
                    if (!rec.Ok)
                    {
                        AppendLog(rec.Message);
                        return;
                    }

                    FillFrom(rec);
                    AppendLog(rec.Message);
                    AppendStatus(rec.DesignStatus, rec.DesignMessage, rec.DesignCheck == null ? null : rec.DesignCheck.StoredHash);
                }
                catch (Exception ex)
                {
                    AppendLog("识别异常：" + ex.Message);
                }
            };

            flow.Controls.Add(btnAdd);
            flow.Controls.Add(btnRemove);
            flow.Controls.Add(btnReset);
            flow.Controls.Add(btnRecognize);
            return flow;
        }

        private static decimal Clamp(decimal value, NumericUpDown control)
        {
            if (value < control.Minimum) return control.Minimum;
            if (value > control.Maximum) return control.Maximum;
            return value;
        }

        private Control BuildParameters()
        {
            var group = new GroupBox { Text = "管路参数", Dock = DockStyle.Fill, Padding = new Padding(8) };

            var table = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 3,
                Padding = new Padding(2)
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));

            _numBendRadius = MakeNumber(15m, 0.5m, 5000m, 2);
            _numOuterDiameter = MakeNumber(12m, 1m, 2000m, 2);
            _numWallThickness = MakeNumber(1m, 0.1m, 500m, 2);
            _numBendRadius.ValueChanged += delegate { RefreshPrecheck(); };

            table.Controls.Add(MakeLabel("弯曲半径 R (mm)"), 0, 0);
            table.Controls.Add(_numBendRadius, 1, 0);
            table.Controls.Add(MakeLabel("外径 (mm)"), 0, 1);
            table.Controls.Add(_numOuterDiameter, 1, 1);
            table.Controls.Add(MakeLabel("壁厚 (mm)"), 0, 2);
            table.Controls.Add(_numWallThickness, 1, 2);

            _btnGenerate = new Button { Text = "生成铜管件", Dock = DockStyle.Fill, Height = 40 };
            _btnGenerate.Click += OnGenerateClick;
            table.SetColumnSpan(_btnGenerate, 1);
            table.SetRowSpan(_btnGenerate, 3);
            table.Controls.Add(_btnGenerate, 2, 0);

            group.Controls.Add(table);
            return group;
        }

        private static Label MakeLabel(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(3, 8, 3, 3)
            };
        }

        private static NumericUpDown MakeNumber(decimal value, decimal min, decimal max, int decimals)
        {
            return new NumericUpDown
            {
                Minimum = min,
                Maximum = max,
                Value = value,
                DecimalPlaces = decimals,
                Increment = 0.5m,
                Width = 90,
                Dock = DockStyle.Left,
                Margin = new Padding(3, 5, 3, 3),
                TextAlign = HorizontalAlignment.Right
            };
        }

        #endregion

        #region 文档上下文

        /// <summary>
        /// 打开插件时判断当前文档：
        /// 空白零件 -> 直接在里面生成；
        /// 已有铜管件 -> 识别点位供修改；
        /// 其他模型 -> 新建零件，等用户点“生成铜管件”。
        /// </summary>
        private void InitializeTarget()
        {
            _targetModel = null;
            try
            {
                IModelDoc2 active = _swApp == null ? null : _swApp.IActiveDoc2 as IModelDoc2;
                if (active == null)
                {
                    CreateTarget();
                    return;
                }

                string kind = Classify(active);
                if (kind == "Tube")
                {
                    _targetModel = active;
                    RecognizedTube rec = new SketchRecognizer().Recognize(_swApp, active);
                    AppendLog(rec.Log.ToString());
                    if (rec.Ok)
                    {
                        FillFrom(rec);
                        AppendLog("已识别当前铜管件，可直接修改点位后生成。");
                        AppendStatus(rec.DesignStatus, rec.DesignMessage,
                            rec.DesignCheck == null ? null : rec.DesignCheck.StoredHash);
                    }
                    else
                    {
                        AppendLog("识别当前铜管件失败：" + rec.Message);
                    }
                }
                else if (kind == "Blank")
                {
                    _targetModel = active;
                    AppendLog("当前是空白零件，将直接在其中生成。");
                }
                else
                {
                    AppendLog("当前零件含其他几何，将新建零件。");
                    CreateTarget();
                }
            }
            catch (Exception ex)
            {
                AppendLog("判断当前文档失败：" + ex.Message);
                CreateTarget();
            }
        }

        private void CreateTarget()
        {
            try
            {
                _targetModel = _swApp == null ? null : _swApp.INewPart() as IModelDoc2;
            }
            catch
            {
                _targetModel = null;
            }

            if (_targetModel != null)
            {
                AppendLog("已新建零件：" + _targetModel.GetTitle() + "，请修改点位后点击“生成铜管件”。");
            }
            else
            {
                AppendLog("无法新建零件，请先在 SOLIDWORKS 中打开一个零件。");
            }
        }

        private static string Classify(IModelDoc2 model)
        {
            if ((model as IPartDoc) == null) return "Other";

            try
            {
                CustomPropertyManager cpm = model.Extension.CustomPropertyManager[""];
                if (cpm != null)
                {
                    string value = "", resolved = "";
                    // 新版：有设计文档即为本插件生成；旧版：有 CT_Points
                    if (cpm.Get4(DesignStore.PropDesign, false, out value, out resolved) &&
                        !string.IsNullOrEmpty(resolved))
                    {
                        return "Tube";
                    }
                    if (cpm.Get4(DesignStore.PropPoints, false, out value, out resolved) &&
                        !string.IsNullOrEmpty(resolved))
                    {
                        return "Tube";
                    }
                }
            }
            catch { }

            bool hasSketch = false;
            bool hasSweep = false;
            bool hasOther = false;

            IFeature feat = model.IFirstFeature();
            while (feat != null)
            {
                string type = feat.GetTypeName2() ?? "";
                string lower = type.ToLowerInvariant();
                if (lower.Contains("sketch")) hasSketch = true;
                else if (lower.Contains("sweep")) hasSweep = true;
                else if (!(lower.Contains("origin") || lower.Contains("plane") ||
                           lower.Contains("coordinate"))) hasOther = true;

                feat = feat.IGetNextFeature();
            }

            if (hasSweep && hasSketch) return "Tube";
            if (hasSketch || hasOther) return "Other";
            return "Blank";
        }

        private void FillFrom(RecognizedTube rec)
        {
            _grid.Rows.Clear();
            for (int i = 0; i < rec.Points.Count; i++)
            {
                TubePoint p = rec.Points[i];
                _grid.Rows.Add(
                    (i + 1).ToString(CultureInfo.InvariantCulture),
                    p.X.ToString("F3", CultureInfo.InvariantCulture),
                    p.Y.ToString("F3", CultureInfo.InvariantCulture),
                    p.Z.ToString("F3", CultureInfo.InvariantCulture));
            }
            Renumber();

            _numBendRadius.Value = Clamp((decimal)rec.BendRadiusMm, _numBendRadius);
            _numOuterDiameter.Value = Clamp((decimal)rec.OuterDiameterMm, _numOuterDiameter);
            _numWallThickness.Value = Clamp((decimal)rec.WallThicknessMm, _numWallThickness);
        }

        #endregion

        #region 点位

        private void ResetPoints()
        {
            if (_grid == null) return;
            _grid.Rows.Clear();
            _grid.Rows.Add("1", "0", "0", "0");
            _grid.Rows.Add("2", "100", "0", "0");
            _grid.Rows.Add("3", "0", "100", "0");
            _grid.Rows[0].ReadOnly = true;
            Renumber();
        }

        private void Renumber()
        {
            for (int i = 0; i < _grid.Rows.Count; i++)
            {
                if (_grid.Rows[i].IsNewRow) continue;
                _grid.Rows[i].Cells[0].Value = (i + 1).ToString(CultureInfo.InvariantCulture);
            }
            if (_grid.Rows.Count > 0) _grid.Rows[0].ReadOnly = true;
        }

        private List<TubePoint> ReadPoints(out string error)
        {
            error = null;
            _grid.EndEdit();

            var list = new List<TubePoint>();
            for (int i = 0; i < _grid.Rows.Count; i++)
            {
                DataGridViewRow row = _grid.Rows[i];
                if (row.IsNewRow) continue;

                double x = 0, y = 0, z = 0;
                if (i > 0)
                {
                    x = ParseCell(row, 1, i, ref error);
                    if (error != null) return null;
                    y = ParseCell(row, 2, i, ref error);
                    if (error != null) return null;
                    z = ParseCell(row, 3, i, ref error);
                    if (error != null) return null;
                }

                list.Add(new TubePoint(x, y, z));
            }

            if (list.Count < 2)
            {
                error = "至少需要 2 个点位。";
                return null;
            }

            return list;
        }

        private static double ParseCell(DataGridViewRow row, int column, int rowIndex, ref string error)
        {
            object raw = row.Cells[column].Value;
            string text = raw == null ? string.Empty : raw.ToString().Trim();
            if (text.Length == 0) return 0.0;

            double value;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)) return value;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return value;

            string axis = column == 1 ? "X" : column == 2 ? "Y" : "Z";
            error = string.Format("第 {0} 行 {1} 不是有效数字：{2}", rowIndex + 1, axis, text);
            return 0.0;
        }

        #endregion

        #region 生成

        /// <summary>点位或半径变化时，后台立即检查圆角能否生成，并把结果显示在日志框。</summary>
        private void RefreshPrecheck()
        {
            if (_log == null || _grid == null || _numBendRadius == null) return;

            string error;
            List<TubePoint> points = ReadPoints(out error);
            string text;
            if (points == null)
            {
                text = "圆角预检：" + error;
            }
            else
            {
                string geometryError = TubeBuilder.ValidateGeometry(points, (double)_numBendRadius.Value);
                text = geometryError == null
                    ? "圆角预检通过：所有拐角均可生成相切圆弧。"
                    : "圆角预检失败：" + geometryError;
            }

            if (text == _lastPrecheck) return;
            _lastPrecheck = text;
            AppendLog(text);
        }

        private void OnGenerateClick(object sender, EventArgs e)
        {
            _btnGenerate.Enabled = false;
            try
            {
                string error;
                List<TubePoint> points = ReadPoints(out error);
                if (points == null)
                {
                    AppendLog("参数错误：" + error);
                    return;
                }

                double outer = (double)_numOuterDiameter.Value;
                double wall = (double)_numWallThickness.Value;
                if (wall * 2 >= outer)
                {
                    AppendLog("参数错误：壁厚必须小于外径的一半。");
                    return;
                }

                string geometryError = TubeBuilder.ValidateGeometry(points, (double)_numBendRadius.Value);
                if (geometryError != null)
                {
                    AppendLog("圆角预检失败：" + geometryError);
                    AppendLog("未创建草图，请修改点位或弯曲半径后重试。");
                    return;
                }
                AppendLog("圆角预检通过，开始生成。");

                var builder = new TubeBuilder();
                BuildResult result = builder.Build(_swApp, points,
                    (double)_numBendRadius.Value, outer, wall, _targetModel);

                AppendLog(result.Log.ToString());
                AppendLog(result.Message);
                AppendStatus(result.DesignStatus, result.DesignMessage, result.DesignHash);
            }
            catch (Exception ex)
            {
                AppendLog("异常：" + ex.Message);
            }
            finally
            {
                _btnGenerate.Enabled = true;
            }
        }

        /// <summary>把设计文档的校验结论醒目地打到日志里。</summary>
        private void AppendStatus(DesignStatus status, string message, string hash)
        {
            string tag;
            switch (status)
            {
                case DesignStatus.Verified:
                    tag = "✔ 哈希校验通过：该零件由 Cool Tools 生成，未检测到人为改动";
                    break;
                case DesignStatus.Modified:
                    tag = "⚠ 检测到人为改动：几何或参数已与设计文档不符";
                    break;
                case DesignStatus.Legacy:
                    tag = "ℹ 旧版本生成：有设计记录，但没有指纹";
                    break;
                default:
                    tag = "ℹ 没有设计文档";
                    break;
            }

            AppendLog("──── " + tag + " ────");
            if (!string.IsNullOrEmpty(message)) AppendLog(message);
            if (!string.IsNullOrEmpty(hash)) AppendLog("指纹 " + hash + "（" + DesignRecord.ShortHash(hash) + "）");
        }

        private void AppendLog(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            _log.AppendText(text.EndsWith("\n", StringComparison.Ordinal) ? text : text + System.Environment.NewLine);
            _log.SelectionStart = _log.TextLength;
            _log.ScrollToCaret();
        }

        #endregion
    }
}
