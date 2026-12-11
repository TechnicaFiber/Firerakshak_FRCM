using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using FRCM.Services;

namespace FRCM.View
{
    public partial class FormDtsCalibration : Form
    {
        public static FormDtsCalibration? Instance { get; private set; }

        private readonly CustomWebSocketClient _wsClient;
        private readonly string _loginRole;

        private const int ChannelCount = 8;
        private CheckBox[] _chkChannels = new CheckBox[ChannelCount];
        private DataGridView _dgvLengthFreq = null!;
        private DataGridView _dgvAccumulation = null!;
        private Button _btnRead = null!;
        private Button _btnSetup = null!;

        public enum AccumulationDisplayMode
        {
            CalculatingTime,   // Displays time in seconds (e.g. 6)
            CalculatingNumber  // Displays raw accumulation count avgnum (e.g. 84000)
        }

        private AccumulationDisplayMode _accMode = AccumulationDisplayMode.CalculatingTime;
        private ContextMenuStrip _accumulationHeaderMenu = null!;
        private ToolStripMenuItem _menuItemCalcTime = null!;
        private ToolStripMenuItem _menuItemCalcNum = null!;
        private bool _isRecalculating = false;

        // Stored raw INI buffer from hardware for non-destructive updates
        private string _lastReadIniPayload = string.Empty;

        public event Action? DtsCalibrationClosed;
        public event Action<string>? DtsOperationStatus;

        public FormDtsCalibration(CustomWebSocketClient wsClient, string loginRole = "Admin")
        {
            _wsClient = wsClient ?? throw new ArgumentNullException(nameof(wsClient));
            _loginRole = loginRole;

            Instance = this;

            InitializeComponent();
            InitializeLayout();

            this.FormClosed += (s, e) =>
            {
                Instance = null;
                DtsCalibrationClosed?.Invoke();
            };

            this.Load += (s, e) =>
            {
                FontSizeHelper.UpdateControlRecursive(this, FontSizeHelper.CurrentMultiplier);
                _dgvLengthFreq?.AutoResizeRows(DataGridViewAutoSizeRowsMode.AllCells);
                _dgvAccumulation?.AutoResizeRows(DataGridViewAutoSizeRowsMode.AllCells);
            };

            this.Shown += async (s, e) =>
            {
                await BtnRead_Click();
            };
        }

        private void InitializeComponent()
        {
            this.SuspendLayout();
            this.AutoScaleDimensions = new SizeF(96F, 96F);
            this.AutoScaleMode = AutoScaleMode.Dpi;

            float scalingFactor = this.DeviceDpi / 96f;

            this.Text = "DTS Hardware Configuration";
            this.Size = new Size((int)(860 * scalingFactor), (int)(560 * scalingFactor));
            this.MinimumSize = new Size((int)(780 * scalingFactor), (int)(500 * scalingFactor));
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = SystemColors.Control;
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            this.MaximizeBox = true;
            this.WindowState = FormWindowState.Maximized;
            this.ResumeLayout(false);
        }

        private void InitializeLayout()
        {
            float scalingFactor = this.DeviceDpi / 96f;
            float fontScaling = FontSizeHelper.GetAutoScaling(this);

            var mainContainer = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding((int)(12 * scalingFactor)),
                BackColor = SystemColors.Control
            };

            mainContainer.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // Channel checkboxes
            mainContainer.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));  // Tables (length/frequency & accumulation)
            mainContainer.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // Buttons row
            mainContainer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            // ----------------------------------------------------
            // SECTION 1: Channel Checkboxes (Channels 1 to 8)
            // ----------------------------------------------------
            var channelGroupPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                Margin = new Padding(0, 0, 0, (int)(8 * scalingFactor))
            };
            channelGroupPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            channelGroupPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            channelGroupPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var lblChannelTitle = new Label
            {
                Text = "Channel",
                ForeColor = Color.FromArgb(200, 60, 40),
                Font = new Font("Segoe UI", 9.5F * fontScaling, FontStyle.Bold),
                AutoSize = true,
                Margin = new Padding((int)(2 * scalingFactor), 0, 0, (int)(4 * scalingFactor))
            };
            channelGroupPanel.Controls.Add(lblChannelTitle, 0, 0);

            var channelRowLayout = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = ChannelCount,
                RowCount = 2,
                Margin = new Padding(0),
                Padding = new Padding(0, 0, 0, (int)(2 * scalingFactor))
            };

            int chColMinWidth = (int)(56 * scalingFactor);
            for (int i = 0; i < ChannelCount; i++)
            {
                channelRowLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, chColMinWidth));
            }
            channelRowLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            channelRowLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            for (int i = 0; i < ChannelCount; i++)
            {
                int chNum = i + 1;
                var lblNum = new Label
                {
                    Text = chNum.ToString(),
                    TextAlign = ContentAlignment.MiddleCenter,
                    AutoSize = true,
                    Anchor = AnchorStyles.None,
                    Font = new Font("Segoe UI", 9F * fontScaling, FontStyle.Regular),
                    Margin = new Padding(0, (int)(2 * scalingFactor), 0, (int)(2 * scalingFactor))
                };
                channelRowLayout.Controls.Add(lblNum, i, 0);

                var chk = new CheckBox
                {
                    AutoSize = true,
                    Anchor = AnchorStyles.None,
                    CheckAlign = ContentAlignment.MiddleCenter,
                    Text = string.Empty,
                    Checked = (chNum <= 3),
                    Margin = new Padding((int)(4 * scalingFactor)),
                    Tag = chNum
                };
                chk.CheckedChanged += (s, e) => RecalculateFrequencyAndAccumulation();
                _chkChannels[i] = chk;
                channelRowLayout.Controls.Add(chk, i, 1);
            }

            channelGroupPanel.Controls.Add(channelRowLayout, 0, 1);
            mainContainer.Controls.Add(channelGroupPanel, 0, 0);

            // ----------------------------------------------------
            // SECTION 2: Dual Grid (Length/Frequency & Accumulation times)
            // ----------------------------------------------------
            var tablesLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0)
            };
            tablesLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            tablesLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            tablesLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            // Left Grid Box: length/frequency
            var pnlLeft = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Padding = new Padding(0, 0, (int)(6 * scalingFactor), 0),
                Margin = new Padding(0)
            };
            pnlLeft.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            pnlLeft.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pnlLeft.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var lblLeft = new Label
            {
                Text = "length/frequency",
                ForeColor = Color.FromArgb(200, 60, 40),
                Font = new Font("Segoe UI", 9.5F * fontScaling, FontStyle.Bold),
                AutoSize = true,
                Margin = new Padding((int)(2 * scalingFactor), 0, 0, (int)(4 * scalingFactor))
            };
            _dgvLengthFreq = CreateStyledGrid();
            _dgvLengthFreq.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "",
                Name = "ColChannel",
                Width = (int)(75 * scalingFactor),
                MinimumWidth = (int)(65 * scalingFactor),
                ReadOnly = true,
                DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter }
            });
            _dgvLengthFreq.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Cable length",
                Name = "ColCableLength",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                MinimumWidth = (int)(100 * scalingFactor),
                DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter }
            });
            _dgvLengthFreq.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Frequency(Hz)",
                Name = "ColFrequency",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                MinimumWidth = (int)(110 * scalingFactor),
                DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter }
            });

            _dgvLengthFreq.CellValueChanged += DgvLengthFreq_CellValueChanged;
            _dgvLengthFreq.CellEndEdit += (s, e) => RecalculateFrequencyAndAccumulation();
            _dgvLengthFreq.EditingControlShowing += (s, e) =>
            {
                if (e.Control is TextBox tb)
                {
                    tb.TextChanged -= DgvLengthFreq_EditingTextChanged;
                    tb.TextChanged += DgvLengthFreq_EditingTextChanged;
                }
            };

            pnlLeft.Controls.Add(lblLeft, 0, 0);
            pnlLeft.Controls.Add(_dgvLengthFreq, 0, 1);
            tablesLayout.Controls.Add(pnlLeft, 0, 0);

            // Right Grid Box: Accumulation times
            var pnlRight = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Padding = new Padding((int)(6 * scalingFactor), 0, 0, 0),
                Margin = new Padding(0)
            };
            pnlRight.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            pnlRight.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pnlRight.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var lblRight = new Label
            {
                Text = "Accumulation times",
                ForeColor = Color.FromArgb(200, 60, 40),
                Font = new Font("Segoe UI", 9.5F * fontScaling, FontStyle.Bold),
                AutoSize = true,
                Margin = new Padding((int)(2 * scalingFactor), 0, 0, (int)(4 * scalingFactor))
            };
            _dgvAccumulation = CreateStyledGrid();
            _dgvAccumulation.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "",
                Name = "ColChannelAcc",
                Width = (int)(75 * scalingFactor),
                MinimumWidth = (int)(65 * scalingFactor),
                ReadOnly = true,
                DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter }
            });

            _accumulationHeaderMenu = new ContextMenuStrip();
            _menuItemCalcTime = new ToolStripMenuItem("Calculating time(s)", null, (s, e) => SetAccumulationMode(AccumulationDisplayMode.CalculatingTime));
            _menuItemCalcNum = new ToolStripMenuItem("Calculating number", null, (s, e) => SetAccumulationMode(AccumulationDisplayMode.CalculatingNumber));
            _accumulationHeaderMenu.Items.Add(_menuItemCalcTime);
            _accumulationHeaderMenu.Items.Add(_menuItemCalcNum);
            UpdateAccumulationMenuChecks();

            _dgvAccumulation.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Calculating time(s) ▼",
                Name = "ColCalcTime",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                MinimumWidth = (int)(160 * scalingFactor),
                DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter }
            });

            _dgvAccumulation.ColumnHeaderMouseClick += (s, e) =>
            {
                if (e.ColumnIndex == _dgvAccumulation.Columns["ColCalcTime"]?.Index)
                {
                    var headerRect = _dgvAccumulation.GetCellDisplayRectangle(e.ColumnIndex, -1, true);
                    UpdateAccumulationMenuChecks();
                    _accumulationHeaderMenu.Show(_dgvAccumulation, new Point(headerRect.Left, headerRect.Bottom));
                }
            };

            pnlRight.Controls.Add(lblRight, 0, 0);
            pnlRight.Controls.Add(_dgvAccumulation, 0, 1);
            tablesLayout.Controls.Add(pnlRight, 1, 0);

            mainContainer.Controls.Add(tablesLayout, 0, 1);

            // Default initial rows for 16 channels
            for (int i = 1; i <= ChannelCount; i++)
            {
                double defaultLength = (i == 1) ? 2000 : (i == 2 ? 3000 : 6000);
                int defaultFreq = 14000;
                int defaultCalcTime = 6;

                _dgvLengthFreq.Rows.Add($"CH {i}", defaultLength.ToString("0"), defaultFreq.ToString());
                _dgvAccumulation.Rows.Add($"CH {i}", defaultCalcTime.ToString());
            }

            // ----------------------------------------------------
            // SECTION 3: Bottom Action Buttons (Read & Setup)
            // ----------------------------------------------------
            var buttonPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 3,
                RowCount = 1,
                Margin = new Padding(0, (int)(10 * scalingFactor), 0, 0)
            };
            buttonPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            buttonPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            buttonPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            buttonPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _btnRead = new Button
            {
                Text = "Read",
                AutoSize = true,
                MinimumSize = new Size((int)(115 * scalingFactor), (int)(36 * scalingFactor)),
                Padding = new Padding((int)(12 * scalingFactor), (int)(4 * scalingFactor), (int)(12 * scalingFactor), (int)(4 * scalingFactor)),
                Font = new Font("Segoe UI", 9.5F * fontScaling),
                UseVisualStyleBackColor = true,
                Margin = new Padding(0)
            };
            _btnRead.Click += async (s, e) => await BtnRead_Click();
            buttonPanel.Controls.Add(_btnRead, 0, 0);

            _btnSetup = new Button
            {
                Text = "Setup",
                AutoSize = true,
                MinimumSize = new Size((int)(115 * scalingFactor), (int)(36 * scalingFactor)),
                Padding = new Padding((int)(12 * scalingFactor), (int)(4 * scalingFactor), (int)(12 * scalingFactor), (int)(4 * scalingFactor)),
                Font = new Font("Segoe UI", 9.5F * fontScaling),
                UseVisualStyleBackColor = true,
                Margin = new Padding(0)
            };
            _btnSetup.Click += async (s, e) => await BtnSetup_Click();
            buttonPanel.Controls.Add(_btnSetup, 2, 0);

            mainContainer.Controls.Add(buttonPanel, 0, 2);

            this.Controls.Add(mainContainer);
        }

        private DataGridView CreateStyledGrid()
        {
            float scalingFactor = this.DeviceDpi / 96f;
            float fontScaling = FontSizeHelper.GetAutoScaling(this);
            int scaledHeaderHeight = Math.Max(36, (int)(40 * scalingFactor));
            int scaledRowHeight = Math.Max(26, (int)(28 * scalingFactor));

            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                ColumnHeadersVisible = true,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                GridColor = Color.LightGray,
                SelectionMode = DataGridViewSelectionMode.CellSelect,
                MultiSelect = false,
                EnableHeadersVisualStyles = false,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
                RowTemplate = { Height = scaledRowHeight, MinimumHeight = scaledRowHeight },
                ColumnHeadersHeight = scaledHeaderHeight,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
            };

            grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9F * fontScaling, FontStyle.Bold);
            grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(235, 238, 242);
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.Black;
            grid.ColumnHeadersDefaultCellStyle.Padding = new Padding((int)(4 * scalingFactor));
            grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.True;

            grid.DefaultCellStyle.Font = new Font("Segoe UI", 9F * fontScaling, FontStyle.Regular);
            grid.DefaultCellStyle.Padding = new Padding((int)(3 * scalingFactor));
            grid.DefaultCellStyle.SelectionBackColor = SystemColors.Highlight;
            grid.DefaultCellStyle.SelectionForeColor = Color.White;

            return grid;
        }

        #region Calculation & Header Dropdown Helpers

        private void UpdateAccumulationMenuChecks()
        {
            _menuItemCalcTime.Checked = (_accMode == AccumulationDisplayMode.CalculatingTime);
            _menuItemCalcNum.Checked = (_accMode == AccumulationDisplayMode.CalculatingNumber);
        }

        private void SetAccumulationMode(AccumulationDisplayMode newMode)
        {
            if (_accMode == newMode) return;
            _accMode = newMode;
            UpdateAccumulationMenuChecks();

            var col = _dgvAccumulation.Columns["ColCalcTime"];
            if (col != null)
            {
                col.HeaderText = (_accMode == AccumulationDisplayMode.CalculatingTime)
                    ? "Calculating time(s) ▼"
                    : "Calculating number ▼";
            }

            for (int i = 0; i < ChannelCount; i++)
            {
                var cell = _dgvAccumulation.Rows[i].Cells["ColCalcTime"];
                var freqVal = _dgvLengthFreq.Rows[i].Cells["ColFrequency"].Value?.ToString();
                int.TryParse(freqVal, out int freq);
                if (freq <= 0) freq = 14000;

                string currentStr = cell.Value?.ToString() ?? "";

                if (_accMode == AccumulationDisplayMode.CalculatingNumber)
                {
                    // Switched from Time (seconds) to Number (counts)
                    if (double.TryParse(currentStr, out double time) && time > 0)
                    {
                        long count = (long)Math.Round(time * freq);
                        cell.Value = count.ToString();
                    }
                    else
                    {
                        cell.Value = (6 * freq).ToString();
                    }
                }
                else
                {
                    // Switched from Number (counts) to Time (seconds)
                    if (long.TryParse(currentStr, out long count) && count > 0)
                    {
                        int time = (int)Math.Round((double)count / freq);
                        if (time <= 0) time = 6;
                        cell.Value = time.ToString();
                    }
                    else
                    {
                        cell.Value = "6";
                    }
                }
            }
        }

        private void DgvLengthFreq_EditingTextChanged(object? sender, EventArgs e)
        {
            if (_isRecalculating || _dgvLengthFreq.CurrentCell == null) return;
            if (_dgvLengthFreq.CurrentCell.ColumnIndex == _dgvLengthFreq.Columns["ColCableLength"]?.Index)
            {
                if (sender is TextBox tb && double.TryParse(tb.Text.Trim(), out double len) && len > 0)
                {
                    int rowIndex = _dgvLengthFreq.CurrentCell.RowIndex;
                    int safeFreq = CalculateSafeFrequency(len);
                    _dgvLengthFreq.Rows[rowIndex].Cells["ColFrequency"].Value = safeFreq.ToString();
                }
            }
        }

        private void DgvLengthFreq_CellValueChanged(object? sender, DataGridViewCellEventArgs e)
        {
            if (_isRecalculating || e.RowIndex < 0) return;
            if (e.ColumnIndex == _dgvLengthFreq.Columns["ColCableLength"]?.Index)
            {
                RecalculateRow(e.RowIndex);
            }
        }

        public static int CalculateSafeFrequency(double cableLength)
        {
            if (cableLength <= 6000)
            {
                return 14000;
            }

            // Optical round-trip: T = 2L / 2e8 = L / 1e8
            // Safe repetition rate: f = 80,000,000 / L
            int freq = (int)(80000000.0 / cableLength);
            if (freq > 14000) freq = 14000;
            if (freq < 2000) freq = 2000;

            // Round to nearest 500 for clean steps
            freq = (int)(Math.Round(freq / 500.0) * 500);
            return freq;
        }

        private void RecalculateRow(int rowIndex)
        {
            if (_isRecalculating || rowIndex < 0 || rowIndex >= ChannelCount) return;
            _isRecalculating = true;
            try
            {
                var val = _dgvLengthFreq.Rows[rowIndex].Cells["ColCableLength"].Value?.ToString();
                if (double.TryParse(val, out double len) && len > 0)
                {
                    int safeFreq = CalculateSafeFrequency(len);
                    _dgvLengthFreq.Rows[rowIndex].Cells["ColFrequency"].Value = safeFreq.ToString();
                }
            }
            finally
            {
                _isRecalculating = false;
            }
        }

        private void RecalculateFrequencyAndAccumulation()
        {
            if (_isRecalculating) return;
            _isRecalculating = true;
            try
            {
                for (int i = 0; i < ChannelCount; i++)
                {
                    var val = _dgvLengthFreq.Rows[i].Cells["ColCableLength"].Value?.ToString();
                    if (double.TryParse(val, out double len) && len > 0)
                    {
                        int safeFreq = CalculateSafeFrequency(len);
                        _dgvLengthFreq.Rows[i].Cells["ColFrequency"].Value = safeFreq.ToString();
                    }
                }
            }
            finally
            {
                _isRecalculating = false;
            }
        }

        #endregion

        #region Protocol Frames & INI Mapping (ADR 0xFF + CMD 0x01 / 0x02)

        /// <summary>
        /// Parses raw DTS INI payload and updates the GUI checkboxes and tables.
        /// </summary>
        private void ParseIniPayload(string iniText)
        {
            if (string.IsNullOrWhiteSpace(iniText)) return;
            _lastReadIniPayload = iniText;

            // 1. Channel Enable Bitmask (chscancfg) from [global] section
            var chscanMatch = Regex.Match(iniText, @"chscancfg\s*=\s*(\d+)", RegexOptions.IgnoreCase);
            if (chscanMatch.Success && int.TryParse(chscanMatch.Groups[1].Value, out int bitmask))
            {
                for (int i = 0; i < ChannelCount; i++)
                {
                    _chkChannels[i].Checked = (bitmask & (1 << i)) != 0;
                }
            }

            // 2. Individual Channel Sections [ch1_basic] .. [ch16_basic]
            for (int i = 1; i <= ChannelCount; i++)
            {
                string sectionHeader = $"[ch{i}_basic]";
                int sectionStart = iniText.IndexOf(sectionHeader, StringComparison.OrdinalIgnoreCase);
                if (sectionStart >= 0)
                {
                    int nextSection = iniText.IndexOf("[", sectionStart + sectionHeader.Length);
                    string sectionContent = (nextSection > sectionStart)
                        ? iniText.Substring(sectionStart, nextSection - sectionStart)
                        : iniText.Substring(sectionStart);

                    // Sensing Length: chlen
                    var chlenMatch = Regex.Match(sectionContent, @"chlen\s*=\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
                    if (chlenMatch.Success)
                    {
                        _dgvLengthFreq.Rows[i - 1].Cells["ColCableLength"].Value = chlenMatch.Groups[1].Value;
                    }

                    // Optical Pulse Frequency: pulsefreq
                    var freqMatch = Regex.Match(sectionContent, @"pulsefreq\s*=\s*(\d+)", RegexOptions.IgnoreCase);
                    int pulseFreq = 14000;
                    if (freqMatch.Success && int.TryParse(freqMatch.Groups[1].Value, out int f))
                    {
                        pulseFreq = f;
                        _dgvLengthFreq.Rows[i - 1].Cells["ColFrequency"].Value = f.ToString();
                    }

                    // Accumulation / Calculating Time: avgnum = calc_time * pulsefreq
                    var avgMatch = Regex.Match(sectionContent, @"avgnum\s*=\s*(\d+)", RegexOptions.IgnoreCase);
                    if (avgMatch.Success && long.TryParse(avgMatch.Groups[1].Value, out long avgnum))
                    {
                        if (_accMode == AccumulationDisplayMode.CalculatingTime)
                        {
                            int calcSeconds = (pulseFreq > 0) ? (int)Math.Round((double)avgnum / pulseFreq) : 6;
                            if (calcSeconds <= 0) calcSeconds = 6;
                            _dgvAccumulation.Rows[i - 1].Cells["ColCalcTime"].Value = calcSeconds.ToString();
                        }
                        else
                        {
                            _dgvAccumulation.Rows[i - 1].Cells["ColCalcTime"].Value = avgnum.ToString();
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Builds modified INI text from _lastReadIniPayload and writes it via Command 0x01 (ADR 0xFF, CMD 0x01).
        /// Preserves unchecked channels, coefficients, and other sections.
        /// </summary>
        private string BuildModifiedIni()
        {
            if (string.IsNullOrWhiteSpace(_lastReadIniPayload))
            {
                throw new InvalidOperationException("No existing DTS configuration available. Please read the configuration from DTS first.");
            }

            // Sync frequency calculation right before generating INI
            RecalculateFrequencyAndAccumulation();

            string ini = _lastReadIniPayload;

            // 1. Calculate and update chscancfg bitmask in [global] section
            int bitmask = 0;
            for (int i = 0; i < ChannelCount; i++)
            {
                if (_chkChannels[i].Checked)
                    bitmask |= (1 << i);
            }

            if (Regex.IsMatch(ini, @"chscancfg\s*=\s*\d+", RegexOptions.IgnoreCase))
            {
                ini = Regex.Replace(ini, @"chscancfg\s*=\s*\d+", $"chscancfg = {bitmask}", RegexOptions.IgnoreCase);
            }
            else if (ini.Contains("[global]", StringComparison.OrdinalIgnoreCase))
            {
                ini = Regex.Replace(ini, @"\[global\]", $"[global]\nchscancfg = {bitmask}", RegexOptions.IgnoreCase);
            }

            // 2. Update each channel section [ch1_basic] .. [ch8_basic] for all channels in the table
            for (int i = 1; i <= ChannelCount; i++)
            {
                string sectionHeader = $"[ch{i}_basic]";
                string lengthStr = _dgvLengthFreq.Rows[i - 1].Cells["ColCableLength"].Value?.ToString() ?? "6000";
                string freqStr = _dgvLengthFreq.Rows[i - 1].Cells["ColFrequency"].Value?.ToString() ?? "14000";
                string accStr = _dgvAccumulation.Rows[i - 1].Cells["ColCalcTime"].Value?.ToString() ?? "6";

                double.TryParse(lengthStr, out double cableLength);
                if (cableLength <= 0) cableLength = 6000;

                int.TryParse(freqStr, out int freq);
                if (freq <= 0) freq = 14000;

                long avgnum;
                if (_accMode == AccumulationDisplayMode.CalculatingTime)
                {
                    int.TryParse(accStr, out int calcTime);
                    if (calcTime <= 0) calcTime = 6;
                    avgnum = (long)Math.Round((double)calcTime * freq);
                }
                else
                {
                    long.TryParse(accStr, out avgnum);
                    if (avgnum <= 0) avgnum = (long)Math.Round(6.0 * freq);
                }

                int sectionStart = ini.IndexOf(sectionHeader, StringComparison.OrdinalIgnoreCase);
                if (sectionStart >= 0)
                {
                    int nextSection = ini.IndexOf("[", sectionStart + sectionHeader.Length);
                    string sectionContent = (nextSection > sectionStart)
                        ? ini.Substring(sectionStart, nextSection - sectionStart)
                        : ini.Substring(sectionStart);

                    string updatedSection = sectionContent;

                    // Replace chlen
                    if (Regex.IsMatch(updatedSection, @"chlen\s*=\s*[\d\.]+", RegexOptions.IgnoreCase))
                    {
                        updatedSection = Regex.Replace(updatedSection, @"chlen\s*=\s*[\d\.]+", $"chlen = {cableLength:0}", RegexOptions.IgnoreCase);
                    }
                    else
                    {
                        updatedSection += $"\nchlen = {cableLength:0}";
                    }

                    // Replace pulsefreq
                    if (Regex.IsMatch(updatedSection, @"pulsefreq\s*=\s*\d+", RegexOptions.IgnoreCase))
                    {
                        updatedSection = Regex.Replace(updatedSection, @"pulsefreq\s*=\s*\d+", $"pulsefreq = {freq}", RegexOptions.IgnoreCase);
                    }
                    else
                    {
                        updatedSection += $"\npulsefreq = {freq}";
                    }

                    // Replace avgnum
                    if (Regex.IsMatch(updatedSection, @"avgnum\s*=\s*\d+", RegexOptions.IgnoreCase))
                    {
                        updatedSection = Regex.Replace(updatedSection, @"avgnum\s*=\s*\d+", $"avgnum = {avgnum}", RegexOptions.IgnoreCase);
                    }
                    else
                    {
                        updatedSection += $"\navgnum = {avgnum}";
                    }

                    ini = ini.Remove(sectionStart, sectionContent.Length).Insert(sectionStart, updatedSection);
                }
                else
                {
                    // If section didn't exist in INI, append it
                    ini += $"\n{sectionHeader}\nchlen = {cableLength:0}\navgnum = {avgnum}\npulsefreq = {freq}\n";
                }
            }

            return ini;
        }

        #endregion

        private async Task BtnRead_Click()
        {
            try
            {
                _btnRead.Enabled = false;
                this.Cursor = Cursors.WaitCursor;
                DtsOperationStatus?.Invoke("Reading DTS Configuration (CMD 0x02)...");

                // Flow: DTSCM -> FRMC -> DTS (CMD 0x02 Query)
                var resp = await _wsClient.SendCommandAsync("GetDtsCalibration", new { });
                if (resp.HasValue && resp.Value.TryGetProperty("Payload", out var payload))
                {
                    if (payload.TryGetProperty("IniPayload", out var iniProp))
                    {
                        string rawIni = iniProp.GetString() ?? "";
                        if (!string.IsNullOrEmpty(rawIni))
                        {
                            ParseIniPayload(rawIni);
                        }
                    }
                }

                DtsOperationStatus?.Invoke("Reading DTS configuration completed successfully.");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to read DTS parameters: {ex.Message}", "Read Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                this.Cursor = Cursors.Default;
                _btnRead.Enabled = true;
            }
        }

        private async Task BtnSetup_Click()
        {
            try
            {
                // 1. Check prerequisite: _lastReadIniPayload must be available
                if (string.IsNullOrWhiteSpace(_lastReadIniPayload))
                {
                    MessageBox.Show(this, "No existing DTS configuration available. Please read the configuration from DTS first.", "Configuration Required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                // 2. Validate at least one channel is selected
                bool anyChecked = _chkChannels.Any(c => c.Checked);
                if (!anyChecked)
                {
                    MessageBox.Show(this, "Please select at least one channel to enable.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                // Ensure frequency and accumulation counts are up to date
                RecalculateFrequencyAndAccumulation();

                // 3. Validate values for all channels
                for (int i = 0; i < ChannelCount; i++)
                {
                    int chNum = i + 1;
                    string lengthStr = _dgvLengthFreq.Rows[i].Cells["ColCableLength"].Value?.ToString() ?? "";
                    string freqStr = _dgvLengthFreq.Rows[i].Cells["ColFrequency"].Value?.ToString() ?? "";
                    string accStr = _dgvAccumulation.Rows[i].Cells["ColCalcTime"].Value?.ToString() ?? "";

                    if (!double.TryParse(lengthStr, out double len) || len <= 0)
                    {
                        MessageBox.Show(this, $"Channel {chNum}: Cable length must be a valid number greater than 0.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    if (!int.TryParse(freqStr, out int freq) || freq <= 0)
                    {
                        MessageBox.Show(this, $"Channel {chNum}: Frequency must be a valid integer greater than 0 (e.g., 14000).", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    if (_accMode == AccumulationDisplayMode.CalculatingTime)
                    {
                        if (!int.TryParse(accStr, out int calcTime) || calcTime <= 0)
                        {
                            MessageBox.Show(this, $"Channel {chNum}: Calculating time must be a valid integer greater than 0.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }
                    }
                    else
                    {
                        if (!long.TryParse(accStr, out long count) || count <= 0)
                        {
                            MessageBox.Show(this, $"Channel {chNum}: Calculating number must be a valid integer greater than 0.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }
                    }
                }

                _btnSetup.Enabled = false;
                this.Cursor = Cursors.WaitCursor;
                DtsOperationStatus?.Invoke("Writing DTS Configuration (CMD 0x01)...");

                // 4. Build non-destructively modified INI
                string modifiedIni = BuildModifiedIni();

                // 5. Flow: DTSCM -> FRMC (WebSocket) -> DTS (WRITE CMD 0x01 + INI Payload)
                var response = await _wsClient.SendCommandAsync("SetDtsCalibration", new
                {
                    IniPayload = modifiedIni
                });

                if (response.HasValue && response.Value.TryGetProperty("Payload", out var payload))
                {
                    bool isSuccess = payload.TryGetProperty("Success", out var successProp) && successProp.GetBoolean();
                    if (isSuccess)
                    {
                        _lastReadIniPayload = modifiedIni;
                        DtsOperationStatus?.Invoke("DTS hardware configuration setup completed successfully.");
                        MessageBox.Show(this, "Set successfully", "Set successfully", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    else
                    {
                        string errorMsg = payload.TryGetProperty("Error", out var errProp) ? errProp.GetString() ?? "Unknown error" : "Failed to write DTS configuration";
                        MessageBox.Show(this, $"Failed to setup DTS hardware configuration: {errorMsg}", "Setup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        DtsOperationStatus?.Invoke($"Setup failed: {errorMsg}");
                    }
                }
                else
                {
                    MessageBox.Show(this, "No response received from FRMC middleware service.", "Communication Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    DtsOperationStatus?.Invoke("Setup failed: No response from middleware service.");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to setup DTS hardware configuration: {ex.Message}", "Setup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                DtsOperationStatus?.Invoke($"Setup error: {ex.Message}");
            }
            finally
            {
                this.Cursor = Cursors.Default;
                _btnSetup.Enabled = true;
            }
        }
    }
}
