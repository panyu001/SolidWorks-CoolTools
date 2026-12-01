using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using SolidWorks.Interop.sldworks;

namespace CoolTools.Features.HeatExchanger
{
    internal sealed class HeatExchangerForm : Form
    {
        private readonly ISldWorks _swApp;
        private IModelDoc2 _targetModel;
        private bool _ready;

        private NumericUpDown _numRows;
        private NumericUpDown _numColumns;
        private NumericUpDown _numTubePitch;
        private NumericUpDown _numRowPitch;
        private CheckBox _chkStaggered;

        private NumericUpDown _numTubeDia;
        private NumericUpDown _numTubeWall;
        private NumericUpDown _numTubeExtra;

        private NumericUpDown _numFinCount;
        private NumericUpDown _numFinPitch;
        private NumericUpDown _numFinThickness;
        private NumericUpDown _numFinMargin;
        private CheckBox _chkEndPlates;
        private NumericUpDown _numPlateThickness;

        private Panel _preview;
        private Label _summary;
        private TextBox _log;
        private Button _btnGenerate;
        private Button _btnClear;

        public HeatExchangerForm(ISldWorks swApp)
        {
            _swApp = swApp;
            InitializeUi();
            WirePreviewEvents();
            InitializeTarget();
            _ready = true;
            RefreshPreview();
        }

        #region 界面

        private void InitializeUi()
        {
            Text = "Cool Tools - 参数化换热器";
            Width = 940;
            Height = 780;
            MinimumSize = new Size(820, 640);
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = false;
            ShowIcon = false;
            Font = new Font("Microsoft YaHei UI", 9F);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(10)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 200));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));

            var hint = new Label
            {
                AutoSize = true,
                Margin = new Padding(3, 3, 3, 8),
                ForeColor = Color.FromArgb(60, 60, 60),
                Text = "单位 mm。第 1 排第 1 个孔位于零件原点，X 沿翅片长度、Y 沿翅片高度、Z 为管走向。\r\n" +
                       "本版生成「翅片 + 直管 + 端板」的简化换热器；U 形弯头（含连续化回路）后续版本再补。"
            };
            root.Controls.Add(hint, 0, 0);
            root.Controls.Add(BuildParameterRow(), 0, 1);
            root.Controls.Add(BuildMiddle(), 0, 2);
            root.Controls.Add(BuildButtons(), 0, 3);

            Controls.Add(root);
        }

        private Control BuildParameterRow()
        {
            var row = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, 6)
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 31));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));

            row.Controls.Add(BuildLayoutGroup(), 0, 0);
            row.Controls.Add(BuildTubeGroup(), 1, 0);
            row.Controls.Add(BuildFinGroup(), 2, 0);
            return row;
        }

        private Control BuildLayoutGroup()
        {
            var group = new GroupBox { Text = "排布", Dock = DockStyle.Fill, Padding = new Padding(8) };

            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 5 };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 5; i++) table.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));

            _numRows = MakeInt(4, 1, 50);
            _numColumns = MakeInt(20, 1, 200);
            _numTubePitch = MakeNumber(25.0m, 1m, 2000m, 2, 0.5m);
            _numRowPitch = MakeNumber(22.0m, 1m, 2000m, 2, 0.5m);
            _chkStaggered = new CheckBox { Text = "叉排（奇数排偏移半个管间距）", Checked = true, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };

            table.Controls.Add(MakeLabel("排数"), 0, 0);
            table.Controls.Add(_numRows, 1, 0);
            table.Controls.Add(MakeLabel("每排孔数"), 0, 1);
            table.Controls.Add(_numColumns, 1, 1);
            table.Controls.Add(MakeLabel("管间距 S1"), 0, 2);
            table.Controls.Add(_numTubePitch, 1, 2);
            table.Controls.Add(MakeLabel("排间距 S2"), 0, 3);
            table.Controls.Add(_numRowPitch, 1, 3);
            table.SetColumnSpan(_chkStaggered, 2);
            table.Controls.Add(_chkStaggered, 0, 4);

            group.Controls.Add(table);
            return group;
        }

        private Control BuildTubeGroup()
        {
            var group = new GroupBox { Text = "铜管", Dock = DockStyle.Fill, Padding = new Padding(8) };

            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4 };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 4; i++) table.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            table.RowStyles[3] = new RowStyle(SizeType.Percent, 100);

            _numTubeDia = MakeNumber(9.52m, 1m, 200m, 2, 0.5m);
            _numTubeWall = MakeNumber(0.35m, 0.1m, 50m, 2, 0.05m);
            _numTubeExtra = MakeNumber(12m, 0m, 500m, 2, 1m);

            table.Controls.Add(MakeLabel("外径"), 0, 0);
            table.Controls.Add(_numTubeDia, 1, 0);
            table.Controls.Add(MakeLabel("壁厚"), 0, 1);
            table.Controls.Add(_numTubeWall, 1, 1);
            table.Controls.Add(MakeLabel("端部伸出"), 0, 2);
            table.Controls.Add(_numTubeExtra, 1, 2);

            var note = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                ForeColor = Color.FromArgb(120, 120, 120),
                Text = "本版为直管贯穿；\r\nU 形弯头下个版本支持。"
            };
            table.SetColumnSpan(note, 2);
            table.Controls.Add(note, 0, 3);

            group.Controls.Add(table);
            return group;
        }

        private Control BuildFinGroup()
        {
            var group = new GroupBox { Text = "翅片 / 端板", Dock = DockStyle.Fill, Padding = new Padding(8) };

            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 4 };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            for (int i = 0; i < 4; i++) table.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));

            _numFinCount = MakeInt(5, 1, 200);
            _numFinPitch = MakeNumber(2.5m, 0.5m, 200m, 2, 0.1m);
            _numFinThickness = MakeNumber(0.12m, 0.02m, 20m, 2, 0.02m);
            _numFinMargin = MakeNumber(8m, 1m, 200m, 2, 0.5m);
            _chkEndPlates = new CheckBox { Text = "生成两端端板", Checked = true, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            _numPlateThickness = MakeNumber(1.5m, 0.2m, 50m, 2, 0.1m);

            table.Controls.Add(MakeLabel("片数"), 0, 0);
            table.Controls.Add(_numFinCount, 1, 0);
            table.Controls.Add(MakeLabel("片距"), 2, 0);
            table.Controls.Add(_numFinPitch, 3, 0);
            table.Controls.Add(MakeLabel("片厚"), 0, 1);
            table.Controls.Add(_numFinThickness, 1, 1);
            table.Controls.Add(MakeLabel("孔边距"), 2, 1);
            table.Controls.Add(_numFinMargin, 3, 1);

            table.SetColumnSpan(_chkEndPlates, 2);
            table.Controls.Add(_chkEndPlates, 0, 2);
            table.Controls.Add(MakeLabel("端板厚"), 2, 2);
            table.Controls.Add(_numPlateThickness, 3, 2);

            var note = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                ForeColor = Color.FromArgb(120, 120, 120),
                Text = "翅片外形 = 孔位包围盒 + 孔边距。"
            };
            table.SetColumnSpan(note, 4);
            table.Controls.Add(note, 0, 3);

            group.Controls.Add(table);
            return group;
        }

        private Control BuildMiddle()
        {
            var table = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0)
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));

            var previewGroup = new GroupBox { Text = "孔位预览", Dock = DockStyle.Fill, Padding = new Padding(8) };

            _summary = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 24,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(70, 70, 70)
            };

            _preview = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
            _preview.Paint += OnPreviewPaint;
            _preview.Resize += delegate { _preview.Invalidate(); };

            // 停靠顺序：先加的（z-order 靠后）先停靠，所以 Bottom 的汇总条要先加，Fill 的预览面板后加
            previewGroup.Controls.Add(_summary);
            previewGroup.Controls.Add(_preview);

            var logGroup = new GroupBox { Text = "日志", Dock = DockStyle.Fill, Padding = new Padding(8) };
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
            logGroup.Controls.Add(_log);

            table.Controls.Add(previewGroup, 0, 0);
            table.Controls.Add(logGroup, 1, 0);
            return table;
        }

        private Control BuildButtons()
        {
            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0, 6, 0, 0)
            };

            _btnGenerate = new Button { Text = "生成换热器", AutoSize = true, Height = 32, Width = 130 };
            _btnGenerate.Click += OnGenerateClick;

            _btnClear = new Button { Text = "清除上次生成", AutoSize = true, Height = 32, Width = 130 };
            _btnClear.Click += OnClearClick;

            var btnReset = new Button { Text = "恢复默认参数", AutoSize = true, Height = 32, Width = 130 };
            btnReset.Click += delegate { ResetDefaults(); };

            flow.Controls.Add(_btnGenerate);
            flow.Controls.Add(_btnClear);
            flow.Controls.Add(btnReset);
            return flow;
        }

        private static Label MakeLabel(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(3, 7, 3, 3)
            };
        }

        private static NumericUpDown MakeNumber(decimal value, decimal min, decimal max, int decimals, decimal increment)
        {
            var box = new NumericUpDown
            {
                Minimum = min,
                Maximum = max,
                Value = value,
                DecimalPlaces = decimals,
                Increment = increment,
                Dock = DockStyle.Left,
                Width = 88,
                Margin = new Padding(3, 4, 3, 3),
                TextAlign = HorizontalAlignment.Right
            };
            return box;
        }

        /// <summary>任一参数变化都重画预览、刷新汇总文字。</summary>
        private void WirePreviewEvents()
        {
            NumericUpDown[] numbers = new NumericUpDown[]
            {
                _numRows, _numColumns, _numTubePitch, _numRowPitch,
                _numTubeDia, _numTubeWall, _numTubeExtra,
                _numFinCount, _numFinPitch, _numFinThickness, _numFinMargin, _numPlateThickness
            };

            foreach (NumericUpDown box in numbers)
            {
                if (box != null) box.ValueChanged += HandleParamChanged;
            }

            _chkStaggered.CheckedChanged += HandleParamChanged;
            _chkEndPlates.CheckedChanged += HandleParamChanged;
        }

        private void HandleParamChanged(object sender, EventArgs e)
        {
            RefreshPreview();
        }

        private static NumericUpDown MakeInt(int value, int min, int max)
        {
            return new NumericUpDown
            {
                Minimum = min,
                Maximum = max,
                Value = value,
                DecimalPlaces = 0,
                Increment = 1,
                Dock = DockStyle.Left,
                Width = 88,
                Margin = new Padding(3, 4, 3, 3),
                TextAlign = HorizontalAlignment.Right
            };
        }

        #endregion

        #region 参数

        /// <summary>从界面读参数。数值范围由 NumericUpDown 自己保证，这里只做装配。</summary>
        private HxParams ReadParams()
        {
            return new HxParams
            {
                Rows = (int)_numRows.Value,
                Columns = (int)_numColumns.Value,
                TubePitch = (double)_numTubePitch.Value,
                RowPitch = (double)_numRowPitch.Value,
                Staggered = _chkStaggered.Checked,

                TubeOuterDia = (double)_numTubeDia.Value,
                TubeWall = (double)_numTubeWall.Value,
                TubeExtraLength = (double)_numTubeExtra.Value,

                FinCount = (int)_numFinCount.Value,
                FinPitch = (double)_numFinPitch.Value,
                FinThickness = (double)_numFinThickness.Value,
                FinMargin = (double)_numFinMargin.Value,

                GenerateEndPlates = _chkEndPlates.Checked,
                EndPlateThickness = (double)_numPlateThickness.Value
            };
        }

        private void ResetDefaults()
        {
            var d = new HxParams();
            _numRows.Value = d.Rows;
            _numColumns.Value = d.Columns;
            _numTubePitch.Value = (decimal)d.TubePitch;
            _numRowPitch.Value = (decimal)d.RowPitch;
            _chkStaggered.Checked = d.Staggered;
            _numTubeDia.Value = (decimal)d.TubeOuterDia;
            _numTubeWall.Value = (decimal)d.TubeWall;
            _numTubeExtra.Value = (decimal)d.TubeExtraLength;
            _numFinCount.Value = d.FinCount;
            _numFinPitch.Value = (decimal)d.FinPitch;
            _numFinThickness.Value = (decimal)d.FinThickness;
            _numFinMargin.Value = (decimal)d.FinMargin;
            _chkEndPlates.Checked = d.GenerateEndPlates;
            _numPlateThickness.Value = (decimal)d.EndPlateThickness;
            RefreshPreview();
        }

        private void InitializeTarget()
        {
            try
            {
                IModelDoc2 active = _swApp == null ? null : _swApp.IActiveDoc2 as IModelDoc2;
                if (active != null && (active as IPartDoc) != null)
                {
                    _targetModel = active;
                    AppendLog("目标零件：" + active.GetTitle() + "（生成时会先清除其中的 HX_ 特征）");
                }
                else
                {
                    AppendLog("当前没有零件文档，生成时会自动新建零件。");
                }
            }
            catch (Exception ex)
            {
                AppendLog("判断当前文档失败：" + ex.Message);
            }
        }

        #endregion

        #region 预览

        private void RefreshPreview()
        {
            if (!_ready) return;

            _preview.Invalidate();

            HxParams p = ReadParams();
            double x0, y0, x1, y1;
            p.GetFinRect(out x0, out y0, out x1, out y1);

            string error = p.Validate();
            string head = string.Format(CultureInfo.CurrentCulture,
                "孔数 {0}（{1} 排 × {2}）｜翅片 {3:F1} × {4:F1} mm｜片组宽 {5:F2} mm｜管长 {6:F1} mm",
                p.HoleCount, p.Rows, p.Columns, x1 - x0, y1 - y0, p.StackWidth, p.TubeSpan);

            _summary.Text = error == null ? head : head + "｜⚠ " + error;
            _summary.ForeColor = error == null ? Color.FromArgb(70, 70, 70) : Color.FromArgb(180, 60, 40);
        }

        private void OnPreviewPaint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.White);

            HxParams p;
            try { p = ReadParams(); }
            catch { return; }

            double x0, y0, x1, y1;
            p.GetFinRect(out x0, out y0, out x1, out y1);

            double w = Math.Max(x1 - x0, 0.001);
            double h = Math.Max(y1 - y0, 0.001);

            const int pad = 14;
            int availableW = Math.Max(_preview.ClientSize.Width - 2 * pad, 10);
            int availableH = Math.Max(_preview.ClientSize.Height - 2 * pad, 10);

            double scale = Math.Min(availableW / w, availableH / h);
            if (scale <= 0 || double.IsInfinity(scale) || double.IsNaN(scale)) return;

            double ox = (_preview.ClientSize.Width - w * scale) / 2.0;
            double oy = (_preview.ClientSize.Height - h * scale) / 2.0;

            using (var outline = new Pen(Color.FromArgb(90, 140, 190), 1f))
            {
                g.DrawRectangle(outline,
                    (float)ox, (float)oy,
                    (float)(w * scale), (float)(h * scale));
            }

            float radius = (float)(p.TubeOuterDia / 2.0 * scale);
            if (radius < 1.6f) radius = 1.6f;

            using (var fill = new SolidBrush(Color.FromArgb(200, 205, 160, 90)))
            using (var edge = new Pen(Color.FromArgb(200, 140, 100, 40), 1f))
            {
                for (int row = 0; row < p.Rows; row++)
                {
                    // 叉排时按实际实现：奇数排整体偏移，而非每隔一个孔偏移，保证与建模一致
                    for (int col = 0; col < p.Columns; col++)
                    {
                        float px = (float)(ox + (p.HoleX(col, row) - x0) * scale);
                        float py = (float)(oy + (y1 - p.HoleY(row)) * scale);
                        g.FillEllipse(fill, px - radius, py - radius, radius * 2, radius * 2);
                        g.DrawEllipse(edge, px - radius, py - radius, radius * 2, radius * 2);
                    }
                }
            }
        }

        #endregion

        #region 生成

        private void OnGenerateClick(object sender, EventArgs e)
        {
            _btnGenerate.Enabled = false;
            try
            {
                HxParams p = ReadParams();

                string error = p.Validate();
                if (error != null)
                {
                    AppendLog("参数预检未通过：" + error);
                    return;
                }

                AppendLog(string.Format("开始生成：{0} 排 × {1} 孔，S1={2:F1}，S2={3:F1}，{4}。",
                    p.Rows, p.Columns, p.TubePitch, p.RowPitch, p.Staggered ? "叉排" : "顺排"));

                var builder = new HeatExchangerBuilder();
                HxBuildResult result = builder.Build(_swApp, p, _targetModel);

                if (result.Model != null) _targetModel = result.Model;
                AppendLog(result.Log.ToString());
                AppendLog(result.Message);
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

        private void OnClearClick(object sender, EventArgs e)
        {
            _btnClear.Enabled = false;
            try
            {
                if (_targetModel == null)
                {
                    AppendLog("当前没有目标零件。");
                    return;
                }

                var builder = new HeatExchangerBuilder();
                var log = new System.Text.StringBuilder();
                int removed = builder.DeletePrevious(_targetModel, log);
                AppendLog(log.ToString());
                AppendLog("已清除 " + removed + " 个 HX_ 特征。");
            }
            catch (Exception ex)
            {
                AppendLog("清除失败：" + ex.Message);
            }
            finally
            {
                _btnClear.Enabled = true;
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
