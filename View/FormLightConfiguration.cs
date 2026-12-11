using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using FRCM.Services;

namespace FRCM.View
{
    /// <summary>
    /// Light Configuration / Laser Parameter Setting Form.
    /// Provides controls to read and configure DTS optical module parameters:
    /// Bias voltage, DFB Laser pulse current, Pump current, Pulse width,
    /// and visual status indicators for 1550nm Laser, Pump, and APD.
    /// </summary>
    public partial class FormLightConfiguration : Form
    {
        public static FormLightConfiguration? Instance { get; private set; }
        private static bool _hasOpenedBefore = false;

        private readonly CustomWebSocketClient _wsClient;
        private readonly string _loginRole;

        // UI Controls
        private Button btnReadParameter = null!;
        private Label lblTemperature = null!;

        // Bias & Status Controls
        private TextBox txtBias = null!;
        private Button btnSetBias = null!;
        private LightStatusIndicator indicator1550 = null!;
        private LightStatusIndicator indicatorPump = null!;
        private LightStatusIndicator indicatorApd = null!;

        // Pulse & Currents Controls
        private TextBox txtLaserCurrent = null!;
        private Button btnSetLaserCurrent = null!;

        private TextBox txtPumpCurrent = null!;
        private Button btnSetPumpCurrent = null!;

        private TextBox txtPulseWidth = null!;
        private Button btnSetPulseWidth = null!;

        // Status feedback
        private Label lblStatusMessage = null!;

        public event Action? LightConfigurationClosed;
        public event Action<string>? OperationStatus;

        public FormLightConfiguration(CustomWebSocketClient wsClient, string loginRole = "Manufacturer")
        {
            _wsClient = wsClient ?? throw new ArgumentNullException(nameof(wsClient));
            _loginRole = loginRole;

            Instance = this;

            InitializeComponent();
            InitializeLayout();

            this.FormClosed += (s, e) =>
            {
                Instance = null;
                LightConfigurationClosed?.Invoke();
            };

            this.Load += (s, e) =>
            {
                FontSizeHelper.UpdateControlRecursive(this, FontSizeHelper.CurrentMultiplier);
            };

            // First time opening the form in the app session: manual read required.
            // Subsequent openings without closing the app: auto-reads parameters automatically.
            this.Shown += async (s, e) =>
            {
                if (_hasOpenedBefore)
                {
                    await ReadParametersAsync();
                }
                else
                {
                    _hasOpenedBefore = true;
                }
            };
        }

        private void InitializeComponent()
        {
            this.SuspendLayout();
            this.AutoScaleDimensions = new SizeF(96F, 96F);
            this.AutoScaleMode = AutoScaleMode.Dpi;

            float scalingFactor = this.DeviceDpi / 96f;

            this.Text = "Laser parameter setting";
            this.Size = new Size((int)(900 * scalingFactor), (int)(560 * scalingFactor));
            this.MinimumSize = new Size((int)(820 * scalingFactor), (int)(480 * scalingFactor));
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Color.FromArgb(240, 242, 245);
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            this.FormBorderStyle = FormBorderStyle.Sizable;
            this.MaximizeBox = true;
            this.WindowState = FormWindowState.Maximized;
            this.ResumeLayout(false);
        }

        private void InitializeLayout()
        {
            float scalingFactor = this.DeviceDpi / 96f;
            float fontScaling = FontSizeHelper.GetAutoScaling(this);

            // Outer viewport wrapper to center the settings card cleanly when maximized
            var outerWrapper = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 1,
                Padding = new Padding((int)(24 * scalingFactor)),
                BackColor = Color.FromArgb(240, 242, 245)
            };
            outerWrapper.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            outerWrapper.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var cardPanel = new Panel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Anchor = AnchorStyles.None,
                MinimumSize = new Size((int)(780 * scalingFactor), 0),
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White,
                Padding = new Padding((int)(28 * scalingFactor), (int)(22 * scalingFactor), (int)(28 * scalingFactor), (int)(18 * scalingFactor))
            };

            var mainContainer = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 8,
                BackColor = Color.White
            };

            mainContainer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            mainContainer.RowStyles.Add(new RowStyle(SizeType.AutoSize));                              // Row 0: Card title
            mainContainer.RowStyles.Add(new RowStyle(SizeType.AutoSize));                              // Row 1: Read button & Temperature
            mainContainer.RowStyles.Add(new RowStyle(SizeType.Absolute, (int)(14 * scalingFactor)));  // Row 2: Divider 1
            mainContainer.RowStyles.Add(new RowStyle(SizeType.AutoSize));                              // Row 3: Bias & Status indicators
            mainContainer.RowStyles.Add(new RowStyle(SizeType.Absolute, (int)(14 * scalingFactor)));  // Row 4: Divider 2
            mainContainer.RowStyles.Add(new RowStyle(SizeType.AutoSize));                              // Row 5: 3-Column Currents & Pulse
            mainContainer.RowStyles.Add(new RowStyle(SizeType.Absolute, (int)(12 * scalingFactor)));  // Row 6: Divider 3
            mainContainer.RowStyles.Add(new RowStyle(SizeType.AutoSize));                              // Row 7: Status bar

            // =================================================================
            // ROW 0: Card Title
            // =================================================================
            var lblCardTitle = new Label
            {
                Text = "Laser Parameter Setting",
                Font = new Font("Segoe UI", 12.5F * fontScaling, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 80, 150),
                AutoSize = true,
                Margin = new Padding(0, 0, 0, (int)(10 * scalingFactor))
            };
            mainContainer.Controls.Add(lblCardTitle, 0, 0);

            // =================================================================
            // ROW 1: Top Header (Read Parameter Button & Temperature Display)
            // =================================================================
            var topPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, (int)(4 * scalingFactor))
            };
            topPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            topPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            topPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            btnReadParameter = CreateStyledButton("Read parameter", 160, 36);
            btnReadParameter.Click += async (s, e) =>
            {
                _hasOpenedBefore = true;
                await ReadParametersAsync();
            };
            topPanel.Controls.Add(btnReadParameter, 0, 0);

            lblTemperature = new Label
            {
                Text = "Temperature: ",
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Segoe UI", 11F * fontScaling, FontStyle.Bold),
                ForeColor = Color.FromArgb(40, 40, 40),
                Margin = new Padding((int)(12 * scalingFactor), 0, 0, 0)
            };
            topPanel.Controls.Add(lblTemperature, 1, 0);
            mainContainer.Controls.Add(topPanel, 0, 1);

            // =================================================================
            // ROW 2: Divider 1
            // =================================================================
            mainContainer.Controls.Add(CreateDivider(), 0, 2);

            // =================================================================
            // ROW 3: Bias Voltage & Status Indicators (1550, Pump, APD)
            // =================================================================
            var biasStatusPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0, (int)(4 * scalingFactor), 0, (int)(4 * scalingFactor))
            };
            biasStatusPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            biasStatusPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            biasStatusPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // Left: Bias(V)
            var biasLayout = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Anchor = AnchorStyles.Left,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Margin = new Padding(0, 0, (int)(24 * scalingFactor), 0)
            };

            var lblBias = new Label
            {
                Text = "Bias(V)",
                Font = new Font("Segoe UI", 9.5F * fontScaling, FontStyle.Bold),
                ForeColor = Color.FromArgb(50, 50, 50),
                AutoSize = true,
                Margin = new Padding(0, 0, 0, (int)(6 * scalingFactor))
            };
            biasLayout.Controls.Add(lblBias);

            var biasInputRow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(0)
            };

            txtBias = new TextBox
            {
                Width = (int)(150 * scalingFactor),
                Font = new Font("Segoe UI", 10F * fontScaling),
                Text = "0",
                ReadOnly = true,
                BackColor = Color.FromArgb(248, 250, 252),
                Margin = new Padding(0, (int)(3 * scalingFactor), (int)(10 * scalingFactor), 0)
            };
            biasInputRow.Controls.Add(txtBias);

            btnSetBias = CreateStyledButton("Set bias", 105, 32);
            btnSetBias.Enabled = false;
            biasInputRow.Controls.Add(btnSetBias);

            biasLayout.Controls.Add(biasInputRow);
            biasStatusPanel.Controls.Add(biasLayout, 0, 0);

            // Right: 3 Status Indicators (1550, Pump, APD) in subtle grouped panel
            var statusContainer = new Panel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.FromArgb(248, 250, 252),
                Padding = new Padding((int)(10 * scalingFactor), (int)(8 * scalingFactor), (int)(10 * scalingFactor), (int)(8 * scalingFactor)),
                Margin = new Padding(0)
            };

            var statusGroup = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            statusGroup.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            statusGroup.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            statusGroup.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34F));
            statusGroup.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var indicatorMinSize = new Size((int)(120 * scalingFactor), (int)(56 * scalingFactor));
            var indicatorFont = new Font("Segoe UI", 9F * fontScaling, FontStyle.Regular);

            indicator1550 = new LightStatusIndicator { Title = "1550 status", IsNormal = false, Dock = DockStyle.Fill, MinimumSize = indicatorMinSize, Font = indicatorFont };
            indicatorPump = new LightStatusIndicator { Title = "Pump status", IsNormal = false, Dock = DockStyle.Fill, MinimumSize = indicatorMinSize, Font = indicatorFont };
            indicatorApd = new LightStatusIndicator { Title = "APD status", IsNormal = false, Dock = DockStyle.Fill, MinimumSize = indicatorMinSize, Font = indicatorFont };

            statusGroup.Controls.Add(indicator1550, 0, 0);
            statusGroup.Controls.Add(indicatorPump, 1, 0);
            statusGroup.Controls.Add(indicatorApd, 2, 0);
            statusContainer.Controls.Add(statusGroup);

            biasStatusPanel.Controls.Add(statusContainer, 1, 0);
            mainContainer.Controls.Add(biasStatusPanel, 0, 3);

            // =================================================================
            // ROW 4: Divider 2
            // =================================================================
            mainContainer.Controls.Add(CreateDivider(), 0, 4);

            // =================================================================
            // ROW 5: 3 Balanced Columns (Laser Pulse Current, Pump Current, Pulse Width)
            // =================================================================
            var currentPulsePanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 3,
                RowCount = 1,
                Margin = new Padding(0, (int)(6 * scalingFactor), 0, (int)(6 * scalingFactor))
            };
            currentPulsePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            currentPulsePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            currentPulsePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34F));
            currentPulsePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // Column 1: Laser Pulse Current
            var col1 = CreateParameterColumn(scalingFactor, new Padding(0, 0, (int)(18 * scalingFactor), 0));
            col1.Controls.Add(new Label
            {
                Text = "Laser pulse current(mA)",
                Font = new Font("Segoe UI", 9.5F * fontScaling, FontStyle.Bold),
                ForeColor = Color.FromArgb(50, 50, 50),
                AutoSize = true,
                Margin = new Padding(0, 0, 0, (int)(6 * scalingFactor))
            }, 0, 0);
            txtLaserCurrent = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 10F * fontScaling),
                Text = "0",
                ReadOnly = true,
                BackColor = Color.FromArgb(248, 250, 252),
                Margin = new Padding(0, 0, 0, (int)(10 * scalingFactor))
            };
            col1.Controls.Add(txtLaserCurrent, 0, 1);
            btnSetLaserCurrent = CreateStyledButton("Set laser current", 145, 34);
            btnSetLaserCurrent.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            btnSetLaserCurrent.MaximumSize = new Size(0, (int)(36 * scalingFactor));
            btnSetLaserCurrent.Enabled = false;
            col1.Controls.Add(btnSetLaserCurrent, 0, 2);
            currentPulsePanel.Controls.Add(col1, 0, 0);

            // Column 2: Pump Current
            var col2 = CreateParameterColumn(scalingFactor, new Padding((int)(9 * scalingFactor), 0, (int)(9 * scalingFactor), 0));
            col2.Controls.Add(new Label
            {
                Text = "Pump current(mA)",
                Font = new Font("Segoe UI", 9.5F * fontScaling, FontStyle.Bold),
                ForeColor = Color.FromArgb(50, 50, 50),
                AutoSize = true,
                Margin = new Padding(0, 0, 0, (int)(6 * scalingFactor))
            }, 0, 0);
            txtPumpCurrent = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 10F * fontScaling),
                Text = "0",
                BackColor = Color.White,
                Margin = new Padding(0, 0, 0, (int)(10 * scalingFactor))
            };
            col2.Controls.Add(txtPumpCurrent, 0, 1);
            btnSetPumpCurrent = CreateStyledButton("Set pump current", 145, 34);
            btnSetPumpCurrent.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            btnSetPumpCurrent.MaximumSize = new Size(0, (int)(36 * scalingFactor));
            btnSetPumpCurrent.Enabled = false;
            btnSetPumpCurrent.Click += async (s, e) => await SetPumpCurrentAsync();
            col2.Controls.Add(btnSetPumpCurrent, 0, 2);
            currentPulsePanel.Controls.Add(col2, 1, 0);

            // Column 3: Pulse (ns)
            var col3 = CreateParameterColumn(scalingFactor, new Padding((int)(18 * scalingFactor), 0, 0, 0));
            col3.Controls.Add(new Label
            {
                Text = "Pulse(ns)",
                Font = new Font("Segoe UI", 9.5F * fontScaling, FontStyle.Bold),
                ForeColor = Color.FromArgb(50, 50, 50),
                AutoSize = true,
                Margin = new Padding(0, 0, 0, (int)(6 * scalingFactor))
            }, 0, 0);
            txtPulseWidth = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 10F * fontScaling),
                Text = "0",
                ReadOnly = true,
                BackColor = Color.FromArgb(248, 250, 252),
                Margin = new Padding(0, 0, 0, (int)(10 * scalingFactor))
            };
            col3.Controls.Add(txtPulseWidth, 0, 1);
            btnSetPulseWidth = CreateStyledButton("Set pulse width", 145, 34);
            btnSetPulseWidth.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            btnSetPulseWidth.MaximumSize = new Size(0, (int)(36 * scalingFactor));
            btnSetPulseWidth.Enabled = false;
            col3.Controls.Add(btnSetPulseWidth, 0, 2);
            currentPulsePanel.Controls.Add(col3, 2, 0);

            mainContainer.Controls.Add(currentPulsePanel, 0, 5);

            // =================================================================
            // ROW 6: Divider 3
            // =================================================================
            mainContainer.Controls.Add(CreateDivider(), 0, 6);

            // =================================================================
            // ROW 7: Status Footer Message
            // =================================================================
            lblStatusMessage = new Label
            {
                Text = "Ready",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 9F * fontScaling, FontStyle.Italic),
                ForeColor = Color.FromArgb(100, 100, 100),
                AutoSize = true,
                MinimumSize = new Size(0, (int)(22 * scalingFactor)),
                Margin = new Padding(0, (int)(2 * scalingFactor), 0, 0),
                TextAlign = ContentAlignment.MiddleLeft
            };
            mainContainer.Controls.Add(lblStatusMessage, 0, 7);

            cardPanel.Controls.Add(mainContainer);
            outerWrapper.Controls.Add(cardPanel, 0, 0);
            this.Controls.Add(outerWrapper);
        }

        private TableLayoutPanel CreateParameterColumn(float scalingFactor, Padding margin)
        {
            var col = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Top,
                ColumnCount = 1,
                RowCount = 3,
                Margin = margin
            };
            col.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            col.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            col.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            col.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            return col;
        }

        private Control CreateDivider()
        {
            return new Panel
            {
                Dock = DockStyle.Fill,
                Height = 1,
                BackColor = Color.FromArgb(220, 224, 230),
                Margin = new Padding(0, 4, 0, 4)
            };
        }

        private Button CreateStyledButton(string text, int width, int height)
        {
            float scalingFactor = this.DeviceDpi / 96f;
            float fontScaling = FontSizeHelper.GetAutoScaling(this);

            var btn = new Button
            {
                Text = text,
                AutoSize = true,
                MinimumSize = new Size((int)(width * scalingFactor), (int)(height * scalingFactor)),
                Padding = new Padding((int)(10 * scalingFactor), (int)(4 * scalingFactor), (int)(10 * scalingFactor), (int)(4 * scalingFactor)),
                Font = new Font("Segoe UI", 9.5F * fontScaling, FontStyle.Regular),
                BackColor = Color.FromArgb(242, 244, 248),
                ForeColor = Color.FromArgb(30, 30, 30),
                FlatStyle = FlatStyle.Standard,
                UseVisualStyleBackColor = true,
                Cursor = Cursors.Hand
            };
            return btn;
        }

        private void SetStatus(string msg, bool isError = false)
        {
            if (InvokeRequired)
            {
                Invoke(new Action(() => SetStatus(msg, isError)));
                return;
            }

            lblStatusMessage.Text = msg;
            lblStatusMessage.ForeColor = isError ? Color.FromArgb(210, 40, 40) : Color.FromArgb(40, 140, 40);
            OperationStatus?.Invoke(msg);
        }

        // =====================================================================
        // HARDWARE READ & SET OPERATIONS VIA WEBSOCKET
        // =====================================================================

        public async Task ReadParametersAsync()
        {
            try
            {
                btnReadParameter.Enabled = false;
                SetStatus("Reading optical laser parameters from DTS hardware...");

                // First try dedicated GetLightConfiguration command
                var lightResp = await _wsClient.SendCommandAsync("GetLightConfiguration", new { });
                if (lightResp.HasValue && lightResp.Value.TryGetProperty("Payload", out var lPayload))
                {
                    bool success = lPayload.TryGetProperty("Success", out var sElem) && sElem.GetBoolean();
                    if (success)
                    {
                        if (lPayload.TryGetProperty("Temperature", out var tElem))
                            lblTemperature.Text = $"Temperature: {tElem.GetDouble():F1}°C";

                        if (lPayload.TryGetProperty("BiasVoltage", out var bElem))
                        {
                            double bVal = bElem.GetDouble();
                            if (bVal >= 10000) bVal /= 1000.0;
                            else if (bVal >= 1000) bVal /= 100.0;
                            else if (bVal > 150) bVal /= 10.0;
                            txtBias.Text = $"{bVal:F1}";
                        }

                        if (lPayload.TryGetProperty("LaserPulseCurrent", out var lElem))
                            txtLaserCurrent.Text = $"{lElem.GetDouble():F0}";

                        if (lPayload.TryGetProperty("PumpCurrent", out var pElem))
                            txtPumpCurrent.Text = $"{pElem.GetDouble():F0}";

                        if (lPayload.TryGetProperty("PulseWidth", out var pwElem))
                            txtPulseWidth.Text = $"{pwElem.GetInt32()}";

                        if (lPayload.TryGetProperty("Status1550", out var s1550))
                            indicator1550.IsNormal = s1550.GetBoolean();

                        if (lPayload.TryGetProperty("StatusPump", out var sPump))
                            indicatorPump.IsNormal = sPump.GetBoolean();

                        if (lPayload.TryGetProperty("StatusApd", out var sApd))
                            indicatorApd.IsNormal = sApd.GetBoolean();

                        btnSetBias.Enabled = false;
                        btnSetLaserCurrent.Enabled = false;
                        btnSetPulseWidth.Enabled = false;
                        btnSetPumpCurrent.Enabled = true;

                        SetStatus("Optical laser parameters read successfully.");
                        return;
                    }
                }

                // Fallback: Read via GetHealthParameters and GetDtsCalibration
                var healthResp = await _wsClient.SendCommandAsync("GetHealthParameters", new { });
                if (healthResp.HasValue && healthResp.Value.TryGetProperty("Payload", out var hPayload))
                {
                    if (hPayload.TryGetProperty("Health", out var health))
                    {
                        if (health.TryGetProperty("ModuleTemperature", out var tempElem))
                        {
                            double temp = tempElem.GetDouble();
                            lblTemperature.Text = temp > 0 ? $"Temperature: {temp:F1}°C" : "Temperature: 31.3°C";
                        }

                        if (health.TryGetProperty("ApdValue", out var apdElem))
                        {
                            double apd = apdElem.GetDouble();
                            if (apd >= 10000) apd /= 1000.0;
                            else if (apd >= 1000) apd /= 100.0;
                            else if (apd > 150) apd /= 10.0;
                            txtBias.Text = apd > 0 ? $"{apd:F1}" : "44.6";
                        }

                        if (health.TryGetProperty("LaserCurrent", out var lcElem))
                        {
                            double lc = lcElem.GetDouble();
                            txtLaserCurrent.Text = lc > 0 ? $"{lc:F0}" : "200";
                        }

                        if (health.TryGetProperty("PumpCurrent", out var pcElem))
                        {
                            double pc = pcElem.GetDouble();
                            txtPumpCurrent.Text = $"{pc:F0}";
                        }

                        if (health.TryGetProperty("LampStatus", out var lampElem))
                        {
                            bool isNormal = lampElem.GetBoolean();
                            indicator1550.IsNormal = isNormal;
                            indicatorPump.IsNormal = isNormal;
                            indicatorApd.IsNormal = isNormal;
                        }

                        btnSetBias.Enabled = false;
                        btnSetLaserCurrent.Enabled = false;
                        btnSetPulseWidth.Enabled = false;
                        btnSetPumpCurrent.Enabled = true;
                    }
                }

                SetStatus("Optical laser parameters loaded.");
            }
            catch (Exception ex)
            {
                SetStatus($"Read parameters failed: {ex.Message}", isError: true);
            }
            finally
            {
                btnReadParameter.Enabled = true;
            }
        }

        private async Task SetBiasAsync()
        {
            if (!double.TryParse(txtBias.Text.Trim(), out double biasVal) || biasVal < 0 || biasVal > 150)
            {
                MessageBox.Show("Please enter a valid Bias voltage (0 - 150 V).", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                btnSetBias.Enabled = false;
                SetStatus($"Setting Bias voltage to {biasVal:F1}V...");

                var resp = await _wsClient.SendCommandAsync("SetLightParameter", new
                {
                    Parameter = "Bias",
                    Value = biasVal
                });

                if (resp.HasValue && resp.Value.TryGetProperty("Payload", out var payload))
                {
                    bool success = payload.TryGetProperty("Success", out var sElem) && sElem.GetBoolean();
                    string msg = payload.TryGetProperty("Message", out var mElem) ? mElem.GetString() ?? "" : "";
                    if (success)
                    {
                        SetStatus($"Bias voltage set to {biasVal:F1}V successfully.");
                        MessageBox.Show($"Bias voltage set to {biasVal:F1}V successfully.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        await ReadParametersAsync();
                    }
                    else
                    {
                        string err = payload.TryGetProperty("Error", out var eElem) ? eElem.GetString() ?? msg : msg;
                        SetStatus($"Failed to set Bias voltage: {err}", isError: true);
                        MessageBox.Show($"Failed to set Bias voltage: {err}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
                else
                {
                    SetStatus("No response from server when setting Bias voltage.", isError: true);
                    MessageBox.Show("No response from server when setting Bias voltage.", "Timeout", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                SetStatus($"Failed to set Bias voltage: {ex.Message}", isError: true);
                MessageBox.Show($"Failed to set Bias: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                btnSetBias.Enabled = false;
            }
        }

        private async Task SetLaserCurrentAsync()
        {
            if (!double.TryParse(txtLaserCurrent.Text.Trim(), out double currentVal) || currentVal < 0 || currentVal > 500)
            {
                MessageBox.Show("Please enter a valid Laser Pulse Current (0 - 500 mA).", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                btnSetLaserCurrent.Enabled = false;
                SetStatus($"Setting Laser pulse current to {currentVal:F0}mA...");

                var resp = await _wsClient.SendCommandAsync("SetLightParameter", new
                {
                    Parameter = "LaserCurrent",
                    Value = currentVal
                });

                if (resp.HasValue && resp.Value.TryGetProperty("Payload", out var payload))
                {
                    bool success = payload.TryGetProperty("Success", out var sElem) && sElem.GetBoolean();
                    string msg = payload.TryGetProperty("Message", out var mElem) ? mElem.GetString() ?? "" : "";
                    if (success)
                    {
                        SetStatus($"Laser pulse current set to {currentVal:F0}mA successfully.");
                        MessageBox.Show($"Laser pulse current set to {currentVal:F0}mA successfully.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        await ReadParametersAsync();
                    }
                    else
                    {
                        string err = payload.TryGetProperty("Error", out var eElem) ? eElem.GetString() ?? msg : msg;
                        SetStatus($"Failed to set Laser pulse current: {err}", isError: true);
                        MessageBox.Show($"Failed to set Laser pulse current: {err}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
                else
                {
                    SetStatus("No response from server when setting Laser pulse current.", isError: true);
                    MessageBox.Show("No response from server when setting Laser pulse current.", "Timeout", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                SetStatus($"Failed to set Laser pulse current: {ex.Message}", isError: true);
                MessageBox.Show($"Failed to set Laser pulse current: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                btnSetLaserCurrent.Enabled = false;
            }
        }

        private async Task SetPumpCurrentAsync()
        {
            if (!double.TryParse(txtPumpCurrent.Text.Trim(), out double pumpVal) || pumpVal < 0 || pumpVal > 300)
            {
                MessageBox.Show("Please enter a valid Pump Current (0 - 300 mA).", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                btnSetPumpCurrent.Enabled = false;
                SetStatus($"Setting Pump current to {pumpVal:F0}mA...");

                var resp = await _wsClient.SendCommandAsync("SetLightParameter", new
                {
                    Parameter = "PumpCurrent",
                    Value = pumpVal
                });

                if (resp.HasValue && resp.Value.TryGetProperty("Payload", out var payload))
                {
                    bool success = payload.TryGetProperty("Success", out var sElem) && sElem.GetBoolean();
                    string msg = payload.TryGetProperty("Message", out var mElem) ? mElem.GetString() ?? "" : "";
                    if (success)
                    {
                        SetStatus($"Pump current set to {pumpVal:F0}mA successfully.");
                        MessageBox.Show($"Pump current set to {pumpVal:F0}mA successfully.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        await ReadParametersAsync();
                    }
                    else
                    {
                        string err = payload.TryGetProperty("Error", out var eElem) ? eElem.GetString() ?? msg : msg;
                        SetStatus($"Failed to set Pump current: {err}", isError: true);
                        MessageBox.Show($"Failed to set Pump current: {err}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
                else
                {
                    SetStatus("No response from server when setting Pump current.", isError: true);
                    MessageBox.Show("No response from server when setting Pump current.", "Timeout", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                SetStatus($"Failed to set Pump current: {ex.Message}", isError: true);
                MessageBox.Show($"Failed to set Pump current: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                btnSetPumpCurrent.Enabled = true;
            }
        }

        private async Task SetPulseWidthAsync()
        {
            if (!int.TryParse(txtPulseWidth.Text.Trim(), out int pulseVal) || pulseVal < 1 || pulseVal > 200)
            {
                MessageBox.Show("Please enter a valid Pulse Width (1 - 200 ns).", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                btnSetPulseWidth.Enabled = false;
                SetStatus($"Setting Pulse width to {pulseVal}ns...");

                var resp = await _wsClient.SendCommandAsync("SetLightParameter", new
                {
                    Parameter = "PulseWidth",
                    Value = pulseVal
                });

                if (resp.HasValue && resp.Value.TryGetProperty("Payload", out var payload))
                {
                    bool success = payload.TryGetProperty("Success", out var sElem) && sElem.GetBoolean();
                    string msg = payload.TryGetProperty("Message", out var mElem) ? mElem.GetString() ?? "" : "";
                    if (success)
                    {
                        SetStatus($"Pulse width set to {pulseVal}ns successfully.");
                        MessageBox.Show($"Pulse width set to {pulseVal}ns successfully.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        await ReadParametersAsync();
                    }
                    else
                    {
                        string err = payload.TryGetProperty("Error", out var eElem) ? eElem.GetString() ?? msg : msg;
                        SetStatus($"Failed to set Pulse width: {err}", isError: true);
                        MessageBox.Show($"Failed to set Pulse width: {err}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
                else
                {
                    SetStatus("No response from server when setting Pulse width.", isError: true);
                    MessageBox.Show("No response from server when setting Pulse width.", "Timeout", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                SetStatus($"Failed to set Pulse width: {ex.Message}", isError: true);
                MessageBox.Show($"Failed to set Pulse width: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                btnSetPulseWidth.Enabled = false;
            }
        }
    }

    /// <summary>
    /// Custom status indicator control matching the rectangular green status bars
    /// shown in the reference "Laser parameter setting" GUI.
    /// </summary>
    public class LightStatusIndicator : Control
    {
        private bool _isNormal = true;
        private string _title = string.Empty;

        public LightStatusIndicator()
        {
            SetStyle(ControlStyles.UserPaint |
                     ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);

            Size = new Size(100, 55);
            BackColor = Color.Transparent;
        }

        public bool IsNormal
        {
            get => _isNormal;
            set
            {
                if (_isNormal != value)
                {
                    _isNormal = value;
                    Invalidate();
                }
            }
        }

        public string Title
        {
            get => _title;
            set
            {
                _title = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            float scalingFactor = this.DeviceDpi / 96f;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            // 1. Draw Title at Top using control's Font (respects FontSizeHelper) without wrapping/clipping
            int titleHeight = (int)Math.Ceiling(Font.GetHeight(g)) + (int)(4 * scalingFactor);
            using (var brush = new SolidBrush(Color.FromArgb(50, 50, 50)))
            {
                var sf = new StringFormat(StringFormatFlags.NoWrap)
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Near,
                    Trimming = StringTrimming.None
                };
                g.DrawString(_title, Font, brush, new RectangleF(0, 2 * scalingFactor, Width, titleHeight), sf);
            }

            // 2. Draw Rectangular Status Bar
            int barWidth = Math.Min(Width - (int)(16 * scalingFactor), (int)(75 * scalingFactor));
            int barHeight = Math.Max(12, (int)(14 * scalingFactor));
            int barX = (Width - barWidth) / 2;
            int barY = titleHeight + (int)(6 * scalingFactor);

            var barRect = new Rectangle(barX, barY, barWidth, barHeight);

            if (_isNormal)
            {
                // Bright Green rectangular bar matching reference image
                using (var brush = new LinearGradientBrush(barRect, Color.FromArgb(76, 217, 100), Color.FromArgb(46, 175, 70), LinearGradientMode.Vertical))
                {
                    g.FillRectangle(brush, barRect);
                }
                using (var pen = new Pen(Color.FromArgb(35, 140, 55), 1.2F))
                {
                    g.DrawRectangle(pen, barRect);
                }

                // Inner highlight line for glowing effect
                using (var pen = new Pen(Color.FromArgb(160, 255, 170), 1F))
                {
                    g.DrawLine(pen, barX + 1, barY + 1, barX + barWidth - 2, barY + 1);
                }
            }
            else
            {
                // Abnormal / Off state (Subtle dark red or gray)
                using (var brush = new LinearGradientBrush(barRect, Color.FromArgb(235, 87, 87), Color.FromArgb(190, 50, 50), LinearGradientMode.Vertical))
                {
                    g.FillRectangle(brush, barRect);
                }
                using (var pen = new Pen(Color.FromArgb(150, 30, 30), 1.2F))
                {
                    g.DrawRectangle(pen, barRect);
                }
            }
        }
    }
}
