using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using SolidWorks.Interop.sldworks;

namespace CoolTools.Features.HoleDim
{
    internal sealed class HoleDimForm : Form
    {
        private readonly ISldWorks _swApp;

        private DataGridView _grid;
        private NumericUpDown _numRowTol;
        private NumericUpDown _numXOffset;
        private NumericUpDown _numYOffset;
        private CheckBox _chkOrigin;
        private TextBox _log;
        private Button _btnBuild;

        private HoleDimResult _last;

        public HoleDimForm(ISldWorks swApp)
        {
            _swApp = swApp;
            InitializeUi();
            Recognize();
        }

        #region 界面

        private void InitializeUi()
        {
            Text = "Cool Tools - 孔位尺寸链";
            Width = 760;
            Height = 740;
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
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 168));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 150));

            var hint = new Label
            {
                AutoSize = true,
                Margin = new Padding(3, 3, 3, 8),
                ForeColor = Color.FromArgb(60, 60, 60),
                Text = "用法：在零件里双击进入草图编辑，再点「重新识别」。\r\n" +
                       "标注规则：以最左下（X 最小、Y 最小）的孔为基准，先标它到草图原点的 X/Y；\r\n" +
                       "同一排的孔从左到右逐段串联 X 尺寸，相邻两排之间用排首孔串联 Y 尺寸。"
            };
            root.Controls.Add(hint, 0, 0);
            root.Controls.Add(BuildGrid(), 0, 1);
            root.Controls.Add(BuildParameters(), 0, 2);
            root.Controls.Add(BuildButtons(), 0, 3);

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
                ReadOnly = true,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };

            _grid.Columns.Add(MakeColumn("序号", 45));
            _grid.Columns.Add(MakeColumn("X (mm)", 90));
            _grid.Columns.Add(MakeColumn("Y (mm)", 90));
            _grid.Columns.Add(MakeColumn("直径 (mm)", 110));
            _grid.Columns.Add(MakeColumn("类型", 70));
            _grid.Columns.Add(MakeColumn("备注", 110));

            return _grid;
        }

        private static DataGridViewTextBoxColumn MakeColumn(string header, int fillWeight)
        {
            return new DataGridViewTextBoxColumn
            {
                HeaderText = header,
                FillWeight = fillWeight,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter }
            };
        }

        private Control BuildParameters()
        {
            var group = new GroupBox { Text = "标注参数", Dock = DockStyle.Fill, Padding = new Padding(8) };

            var table = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 4,
                RowCount = 3,
                Padding = new Padding(2)
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));

            _numRowTol = MakeNumber(0.5m, 0m, 50m, 3);
            _numXOffset = MakeNumber(12m, 1m, 500m, 2);
            _numYOffset = MakeNumber(12m, 1m, 500m, 2);

            table.Controls.Add(MakeLabel("同排判定容差 (mm)"), 0, 0);
            table.Controls.Add(_numRowTol, 1, 0);
            table.Controls.Add(MakeLabel("水平尺寸偏移 (mm)"), 0, 1);
            table.Controls.Add(_numXOffset, 1, 1);
            table.Controls.Add(MakeLabel("竖直尺寸偏移 (mm)"), 2, 1);
            table.Controls.Add(_numYOffset, 3, 1);
            table.Controls.Add(MakeLabel("水平/竖直偏移：尺寸线离孔中心的距离"), 2, 0);
            table.SetColumnSpan(table.GetControlFromPosition(2, 0), 2);

            _chkOrigin = new CheckBox
            {
                Text = "把基准孔标到草图原点",
                Checked = true,
                AutoSize = true,
                Margin = new Padding(3, 10, 3, 3)
            };
            table.Controls.Add(_chkOrigin, 0, 2);
            table.SetColumnSpan(_chkOrigin, 2);

            group.Controls.Add(table);
            return group;
        }

        private Control BuildButtons()
        {
            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0, 6, 0, 0)
            };

            var btnRecognize = new Button { Text = "重新识别", AutoSize = true };
            btnRecognize.Click += delegate { Recognize(); };

            _btnBuild = new Button { Text = "生成尺寸链", AutoSize = true, Width = 140 };
            _btnBuild.Click += delegate { OnBuildClick(); };

            flow.Controls.Add(btnRecognize);
            flow.Controls.Add(_btnBuild);
            return flow;
        }

        private static Label MakeLabel(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(3, 9, 3, 3),
                ForeColor = Color.FromArgb(60, 60, 60)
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
                Width = 88,
                Dock = DockStyle.Left,
                Margin = new Padding(3, 6, 3, 3),
                TextAlign = HorizontalAlignment.Right
            };
        }

        #endregion

        #region 动作

        private void Recognize()
        {
            try
            {
                HoleDimResult rec = new HoleDimRecognizer().Recognize(_swApp);
                _last = rec;
                AppendLog(rec.Log.ToString());
                AppendLog(rec.Message);

                _grid.Rows.Clear();
                if (!rec.Ok)
                {
                    _btnBuild.Enabled = false;
                    return;
                }

                foreach (HoleDimPoint hole in rec.Holes)
                {
                    string dia = hole.IsRing
                        ? string.Format(CultureInfo.InvariantCulture, "Ø{0:F2} / Ø{1:F2}",
                            hole.InnerRadiusMm * 2.0, hole.OuterRadiusMm * 2.0)
                        : string.Format(CultureInfo.InvariantCulture, "Ø{0:F2}", hole.OuterRadiusMm * 2.0);

                    int index = _grid.Rows.Add(
                        hole.Index.ToString(CultureInfo.InvariantCulture),
                        hole.XMm.ToString("F3", CultureInfo.InvariantCulture),
                        hole.YMm.ToString("F3", CultureInfo.InvariantCulture),
                        dia,
                        hole.TypeText,
                        hole.IsBase ? "基准（最左下）" : "");

                    if (hole.IsBase)
                    {
                        _grid.Rows[index].DefaultCellStyle.BackColor = Color.FromArgb(255, 245, 200);
                    }
                }

                _btnBuild.Enabled = true;
            }
            catch (Exception ex)
            {
                _last = null;
                _btnBuild.Enabled = false;
                AppendLog("识别异常：" + ex.Message);
            }
        }

        private void OnBuildClick()
        {
            if (_last == null || !_last.Ok)
            {
                AppendLog("还没有识别到孔位，先进入草图编辑再点「重新识别」。");
                return;
            }

            var options = new HoleDimOptions
            {
                RowToleranceMm = (double)_numRowTol.Value,
                XOffsetMm = (double)_numXOffset.Value,
                YOffsetMm = (double)_numYOffset.Value,
                DimensionToOrigin = _chkOrigin.Checked
            };

            _btnBuild.Enabled = false;
            try
            {
                HoleDimBuildResult result = new HoleDimBuilder().Build(_swApp, _last, options);
                AppendLog(result.Log.ToString());
                AppendLog(result.Message);

                if (result.Ok)
                {
                    // 尺寸已经驱动几何，重新识别一次刷新表格与约束状态
                    Recognize();
                }
            }
            catch (Exception ex)
            {
                AppendLog("生成异常：" + ex.Message);
            }
            finally
            {
                _btnBuild.Enabled = true;
            }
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
