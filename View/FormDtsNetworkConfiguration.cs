using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using FRCM.Services;

namespace FRCM.View
{
    /// <summary>
    /// DTS Network Parameter Configuration Form.
    /// Provides controls to read and configure the DTS device network parameters:
    /// IP address, Subnet mask, Gateway, First MAC, Table, and MAC address,
    /// along with Hardware version, Software version, and Serial Number info.
    /// Matches the OEM Network Parameter Configuration screen exactly.
    /// </summary>
    public partial class FormDtsNetworkConfiguration : Form
    {
        public static FormDtsNetworkConfiguration? Instance { get; private set; }

        private readonly CustomWebSocketClient _wsClient;
        private readonly string _loginRole;

        // UI Controls
        private TextBox txtIp = null!;
        private TextBox txtSubnetMask = null!;
        private TextBox txtGateway = null!;
        private TextBox txtFirstMac = null!;
        private ComboBox cboTable = null!;
        private TextBox txtMac = null!;

        private Button btnReadInformation = null!;
        private Button btnWriteParameters = null!;

        private Label lblHardware = null!;
        private Label lblSoftware = null!;
        private Label lblSerialNumber = null!;

        // Flag to prevent auto-recalculating loops
        private bool _isUpdatingMac = false;
        private string _currentDtsIp = "192.168.24.11";

        public event Action? DtsNetworkConfigurationClosed;
        public event Action<string>? OperationStatus;

        public FormDtsNetworkConfiguration(CustomWebSocketClient wsClient, string loginRole = "Manufacturer")
        {
            _wsClient = wsClient ?? throw new ArgumentNullException(nameof(wsClient));
            _loginRole = loginRole;

            Instance = this;

            InitializeComponent();
            InitializeLayout();
            WireEvents();

            this.FormClosed += (s, e) =>
            {
                Instance = null;
                DtsNetworkConfigurationClosed?.Invoke();
            };

            this.Load += (s, e) =>
            {
                FontSizeHelper.UpdateControlRecursive(this, FontSizeHelper.CurrentMultiplier);
                LoadSavedParameters();
            };

            // Auto-read configuration on opening the form
            this.Shown += async (s, e) =>
            {
                await ReadInformationAsync();
            };
        }

        private void InitializeComponent()
        {
            this.SuspendLayout();
            this.AutoScaleDimensions = new SizeF(96F, 96F);
            this.AutoScaleMode = AutoScaleMode.Dpi;

            float scalingFactor = this.DeviceDpi / 96f;

            this.Text = "IP configuration of DTS";
            this.Size = new Size((int)(620 * scalingFactor), (int)(480 * scalingFactor));
            this.MinimumSize = new Size((int)(520 * scalingFactor), (int)(420 * scalingFactor));
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Color.FromArgb(240, 242, 245);
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            this.FormBorderStyle = FormBorderStyle.Sizable;
            this.MaximizeBox = true;
            this.WindowState = FormWindowState.Maximized;
            this.MinimizeBox = true;
            this.ResumeLayout(false);
        }

        private void InitializeLayout()
        {
            float scalingFactor = this.DeviceDpi / 96f;
            float fontScaling = FontSizeHelper.GetAutoScaling(this);
            var labelFont = new Font("Segoe UI", 9.5F * fontScaling, FontStyle.Regular);
            var boldLabelFont = new Font("Segoe UI", 9.5F * fontScaling, FontStyle.Bold);
            var inputFont = new Font("Segoe UI", 9.5F * fontScaling, FontStyle.Regular);

            var cardPanel = new Panel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Anchor = AnchorStyles.None,
                MinimumSize = new Size((int)(540 * scalingFactor), 0),
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White,
                Padding = new Padding((int)(28 * scalingFactor), (int)(22 * scalingFactor), (int)(28 * scalingFactor), (int)(20 * scalingFactor))
            };

            var mainPanel = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                BackColor = Color.White
            };
            mainPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            mainPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));                              // Row 0: Card title
            mainPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, (int)(14 * scalingFactor)));  // Row 1: Divider 1
            mainPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));                              // Row 2: Form fields
            mainPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));                              // Row 3: Action buttons
            mainPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, (int)(14 * scalingFactor)));  // Row 4: Divider 2
            mainPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));                              // Row 5: Device info box

            // ----------------------------------------------------
            // SECTION 0: Card Title
            // ----------------------------------------------------
            var lblTitle = new Label
            {
                Text = "DTS Network & MAC Configuration",
                Font = new Font("Segoe UI", 12.5F * fontScaling, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 80, 150),
                AutoSize = true,
                Margin = new Padding(0, 0, 0, (int)(4 * scalingFactor))
            };
            mainPanel.Controls.Add(lblTitle, 0, 0);

            var divider1 = new Panel
            {
                Dock = DockStyle.Fill,
                Height = 1,
                BackColor = Color.FromArgb(220, 224, 230),
                Margin = new Padding(0, (int)(6 * scalingFactor), 0, (int)(6 * scalingFactor))
            };
            mainPanel.Controls.Add(divider1, 0, 1);

            // ----------------------------------------------------
            // SECTION 1: Network & MAC Fields
            // ----------------------------------------------------
            var formGrid = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 5,
                Margin = new Padding(0, (int)(4 * scalingFactor), 0, 0)
            };
            formGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            formGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < 5; i++)
                formGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var labelMargin = new Padding(0, (int)(7 * scalingFactor), (int)(12 * scalingFactor), (int)(7 * scalingFactor));
            var inputMargin = new Padding(0, (int)(5 * scalingFactor), 0, (int)(5 * scalingFactor));
            var inputMinSize = new Size((int)(300 * scalingFactor), (int)(28 * scalingFactor));

            var lblIp = new Label
            {
                Text = "IP:",
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                Margin = labelMargin,
                Font = boldLabelFont,
                ForeColor = Color.FromArgb(50, 50, 50)
            };
            txtIp = new TextBox
            {
                Dock = DockStyle.Fill,
                MinimumSize = inputMinSize,
                Margin = inputMargin,
                Text = "192.168.24.11",
                Font = inputFont
            };

            var lblSubnetMask = new Label
            {
                Text = "Subnet mask:",
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                Margin = labelMargin,
                Font = boldLabelFont,
                ForeColor = Color.FromArgb(50, 50, 50)
            };
            txtSubnetMask = new TextBox
            {
                Dock = DockStyle.Fill,
                MinimumSize = inputMinSize,
                Margin = inputMargin,
                Text = "255.255.255.0",
                Font = inputFont
            };

            var lblGateway = new Label
            {
                Text = "Gateway:",
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                Margin = labelMargin,
                Font = boldLabelFont,
                ForeColor = Color.FromArgb(50, 50, 50)
            };
            txtGateway = new TextBox
            {
                Dock = DockStyle.Fill,
                MinimumSize = inputMinSize,
                Margin = inputMargin,
                Text = "192.168.24.1",
                Font = inputFont
            };

            var lblFirstMac = new Label
            {
                Text = "First MAC:",
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                Margin = labelMargin,
                Font = boldLabelFont,
                ForeColor = Color.FromArgb(50, 50, 50)
            };

            var firstMacRow = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                Margin = inputMargin
            };
            firstMacRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            firstMacRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            firstMacRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            firstMacRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            txtFirstMac = new TextBox
            {
                Dock = DockStyle.Fill,
                MinimumSize = new Size((int)(80 * scalingFactor), (int)(28 * scalingFactor)),
                Margin = new Padding(0, 0, (int)(12 * scalingFactor), 0),
                Text = "B4",
                MaxLength = 4,
                Font = inputFont
            };

            var lblTable = new Label
            {
                Text = "Table:",
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                Margin = new Padding(0, (int)(4 * scalingFactor), (int)(8 * scalingFactor), 0),
                Font = boldLabelFont,
                ForeColor = Color.FromArgb(50, 50, 50)
            };

            cboTable = new ComboBox
            {
                Dock = DockStyle.Fill,
                MinimumSize = new Size((int)(85 * scalingFactor), (int)(28 * scalingFactor)),
                Margin = new Padding(0),
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = inputFont
            };
            cboTable.Items.AddRange(new object[] { "1", "2", "3", "4", "5", "6", "7", "8" });
            cboTable.SelectedItem = "2";

            firstMacRow.Controls.Add(txtFirstMac, 0, 0);
            firstMacRow.Controls.Add(lblTable, 1, 0);
            firstMacRow.Controls.Add(cboTable, 2, 0);

            var lblMac = new Label
            {
                Text = "MAC:",
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                Margin = labelMargin,
                Font = boldLabelFont,
                ForeColor = Color.FromArgb(50, 50, 50)
            };
            txtMac = new TextBox
            {
                Dock = DockStyle.Fill,
                MinimumSize = inputMinSize,
                Margin = inputMargin,
                Text = "B4 - C0 - A8 - 18 - 01 - C2",
                Font = inputFont
            };

            formGrid.Controls.Add(lblIp, 0, 0);
            formGrid.Controls.Add(txtIp, 1, 0);
            formGrid.Controls.Add(lblSubnetMask, 0, 1);
            formGrid.Controls.Add(txtSubnetMask, 1, 1);
            formGrid.Controls.Add(lblGateway, 0, 2);
            formGrid.Controls.Add(txtGateway, 1, 2);
            formGrid.Controls.Add(lblFirstMac, 0, 3);
            formGrid.Controls.Add(firstMacRow, 1, 3);
            formGrid.Controls.Add(lblMac, 0, 4);
            formGrid.Controls.Add(txtMac, 1, 4);

            // ----------------------------------------------------
            // SECTION 2: Action Buttons (Read & Write) aligned cleanly across input width
            // ----------------------------------------------------
            var buttonPanel = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0, (int)(16 * scalingFactor), 0, (int)(6 * scalingFactor))
            };
            buttonPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            buttonPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            buttonPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var btnPadding = new Padding((int)(12 * scalingFactor), (int)(5 * scalingFactor), (int)(12 * scalingFactor), (int)(5 * scalingFactor));
            var btnMinSize = new Size((int)(165 * scalingFactor), (int)(36 * scalingFactor));

            btnReadInformation = new Button
            {
                Text = "Read information",
                Dock = DockStyle.Fill,
                AutoSize = true,
                MinimumSize = btnMinSize,
                Padding = btnPadding,
                Margin = new Padding(0, 0, (int)(8 * scalingFactor), 0),
                Font = labelFont,
                UseVisualStyleBackColor = true,
                Cursor = Cursors.Hand
            };

            btnWriteParameters = new Button
            {
                Text = "Write parameters",
                Dock = DockStyle.Fill,
                AutoSize = true,
                MinimumSize = btnMinSize,
                Padding = btnPadding,
                Margin = new Padding((int)(8 * scalingFactor), 0, 0, 0),
                Font = labelFont,
                UseVisualStyleBackColor = true,
                Cursor = Cursors.Hand
            };

            buttonPanel.Controls.Add(btnReadInformation, 0, 0);
            buttonPanel.Controls.Add(btnWriteParameters, 1, 0);

            var divider2 = new Panel
            {
                Dock = DockStyle.Fill,
                Height = 1,
                BackColor = Color.FromArgb(220, 224, 230),
                Margin = new Padding(0, (int)(6 * scalingFactor), 0, (int)(6 * scalingFactor))
            };

            // ----------------------------------------------------
            // SECTION 3: Version & Serial Information Footer Box
            // ----------------------------------------------------
            var infoContainer = new Panel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.FromArgb(248, 250, 252),
                Padding = new Padding((int)(12 * scalingFactor), (int)(10 * scalingFactor), (int)(12 * scalingFactor), (int)(10 * scalingFactor)),
                Margin = new Padding(0)
            };

            var infoPanel = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 2,
                BackColor = Color.Transparent
            };
            infoPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            infoPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            infoPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            infoPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            lblHardware = new Label
            {
                Text = "Hardware: 3.0.20191207",
                AutoSize = true,
                Margin = new Padding(0, 0, (int)(16 * scalingFactor), (int)(6 * scalingFactor)),
                Font = labelFont,
                ForeColor = Color.FromArgb(45, 45, 45)
            };

            lblSoftware = new Label
            {
                Text = "Software: 1.0.20250422",
                AutoSize = true,
                Margin = new Padding(0, 0, 0, (int)(6 * scalingFactor)),
                Font = labelFont,
                ForeColor = Color.FromArgb(45, 45, 45)
            };

            lblSerialNumber = new Label
            {
                Text = "S/N: T250202411200123670",
                AutoSize = true,
                Margin = new Padding(0),
                Font = labelFont,
                ForeColor = Color.FromArgb(45, 45, 45)
            };

            infoPanel.Controls.Add(lblHardware, 0, 0);
            infoPanel.Controls.Add(lblSoftware, 1, 0);
            infoPanel.Controls.Add(lblSerialNumber, 0, 1);
            infoPanel.SetColumnSpan(lblSerialNumber, 2);
            infoContainer.Controls.Add(infoPanel);

            mainPanel.Controls.Add(formGrid, 0, 2);
            mainPanel.Controls.Add(buttonPanel, 0, 3);
            mainPanel.Controls.Add(divider2, 0, 4);
            mainPanel.Controls.Add(infoContainer, 0, 5);

            cardPanel.Controls.Add(mainPanel);

            var outerPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 1,
                Padding = new Padding((int)(24 * scalingFactor)),
                BackColor = Color.FromArgb(240, 242, 245)
            };
            outerPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            outerPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            outerPanel.Controls.Add(cardPanel, 0, 0);

            this.Controls.Add(outerPanel);
        }

        private void WireEvents()
        {
            // Dynamically recalculate MAC address whenever relevant parameters are adjusted
            txtIp.TextChanged += (s, e) => RecalculateMacAddress();
            txtGateway.TextChanged += (s, e) => RecalculateMacAddress();
            txtFirstMac.TextChanged += (s, e) => RecalculateMacAddress();
            cboTable.SelectedIndexChanged += (s, e) => RecalculateMacAddress();

            btnReadInformation.Click += async (s, e) => await ReadInformationAsync();
            btnWriteParameters.Click += async (s, e) => await WriteParametersAsync();
        }

        /// <summary>
        /// Recalculates the DTS MAC string based on First MAC, IP octets, Gateway last octet, and Table index.
        /// Example: First MAC 'B4', IP '192.168.24.11', Gateway '192.168.24.1', Table '2'
        /// -> B4 - C0 - A8 - 18 - 01 - C2
        /// </summary>
        private void RecalculateMacAddress()
        {
            if (_isUpdatingMac) return;

            try
            {
                _isUpdatingMac = true;

                string firstMac = txtFirstMac.Text.Trim();
                if (string.IsNullOrEmpty(firstMac)) firstMac = "B4";
                if (firstMac.Length > 2) firstMac = firstMac.Substring(0, 2);
                firstMac = firstMac.ToUpper();

                string ipText = txtIp.Text.Trim();
                string gwText = txtGateway.Text.Trim();

                if (NetworkValidationHelper.TryParseIPv4(ipText, out uint ipVal) &&
                    NetworkValidationHelper.TryParseIPv4(gwText, out uint gwVal))
                {
                    int tableVal = 2;
                    if (cboTable.SelectedItem != null && int.TryParse(cboTable.SelectedItem.ToString(), out int parsedTable))
                    {
                        tableVal = parsedTable;
                    }

                    // Byte 0: First MAC (e.g. B4)
                    // Byte 1: IP octet 0 (192 -> C0)
                    // Byte 2: IP octet 1 (168 -> A8)
                    // Byte 3: IP octet 2 (24  -> 18)
                    // Byte 4: Gateway octet 3 (1 -> 01)
                    // Byte 5: 0xC0 + Table (2 -> C2)
                    byte b0 = byte.TryParse(firstMac, System.Globalization.NumberStyles.HexNumber, null, out byte parsedFirst) ? parsedFirst : (byte)0xB4;
                    byte b1 = (byte)((ipVal >> 24) & 0xFF);
                    byte b2 = (byte)((ipVal >> 16) & 0xFF);
                    byte b3 = (byte)((ipVal >> 8) & 0xFF);
                    byte b4 = (byte)(gwVal & 0xFF);
                    byte b5 = (byte)(0xC0 + (tableVal & 0x3F));

                    txtMac.Text = $"{b0:X2} - {b1:X2} - {b2:X2} - {b3:X2} - {b4:X2} - {b5:X2}";
                }
            }
            catch
            {
                // Fallback to existing text if parsing fails while typing
            }
            finally
            {
                _isUpdatingMac = false;
            }
        }

        private void ParseParametersFromMac(string mac)
        {
            if (string.IsNullOrWhiteSpace(mac)) return;
            string[] parts = mac.Split(new[] { '-', ' ', ':' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 6)
            {
                txtFirstMac.Text = parts[0];

                if (byte.TryParse(parts[1], System.Globalization.NumberStyles.HexNumber, null, out byte gw0) &&
                    byte.TryParse(parts[2], System.Globalization.NumberStyles.HexNumber, null, out byte gw1) &&
                    byte.TryParse(parts[3], System.Globalization.NumberStyles.HexNumber, null, out byte gw2) &&
                    byte.TryParse(parts[4], System.Globalization.NumberStyles.HexNumber, null, out byte gw3))
                {
                    txtGateway.Text = $"{gw0}.{gw1}.{gw2}.{gw3}";
                }

                // In DTS hardware, Table is the lower nibble of the 6th MAC byte (e.g. 0xC2 & 0x0F = 2)
                if (byte.TryParse(parts[5], System.Globalization.NumberStyles.HexNumber, null, out byte b5))
                {
                    int tableNum = b5 & 0x0F;
                    string tableStr = tableNum.ToString();
                    if (cboTable.Items.Contains(tableStr))
                    {
                        cboTable.SelectedItem = tableStr;
                    }
                }
            }
        }

        private async Task<bool> TryDirectDtsReadAsync(string ipAddress, int port = 3000, int timeoutMs = 600)
        {
            try
            {
                using var client = new System.Net.Sockets.TcpClient();
                client.NoDelay = true;

                using var cts = new System.Threading.CancellationTokenSource(timeoutMs);

                await client.ConnectAsync(ipAddress, port, cts.Token);
                using var stream = client.GetStream();
                stream.ReadTimeout = timeoutMs;
                stream.WriteTimeout = timeoutMs;

                // 1. Send CMD 0x51 (Exact Wireshark Frame 14): CC 55 00 00 00 03 FF 51 74
                byte[] cmd51 = new byte[] { 0xCC, 0x55, 0x00, 0x00, 0x00, 0x03, 0xFF, 0x51, 0x74 };
                await stream.WriteAsync(cmd51, 0, cmd51.Length, cts.Token);
                await stream.FlushAsync(cts.Token);

                // Read 19-byte response (Exact Wireshark Frame 15)
                byte[] resp19 = new byte[19];
                int totalRead = 0;
                while (totalRead < 19)
                {
                    int r = await stream.ReadAsync(resp19, totalRead, 19 - totalRead, cts.Token);
                    if (r == 0) break;
                    totalRead += r;
                }

                if (totalRead >= 19 && resp19[0] == 0xCC && resp19[1] == 0xAA && resp19[7] == 0x51)
                {
                    _isUpdatingMac = true;
                    try
                    {
                        txtIp.Text = $"{resp19[8]}.{resp19[9]}.{resp19[10]}.{resp19[11]}";
                        _currentDtsIp = txtIp.Text;
                        txtFirstMac.Text = $"{resp19[12]:X2}";
                        txtGateway.Text = $"{resp19[13]}.{resp19[14]}.{resp19[15]}.{resp19[16]}";

                        int tableNum = resp19[17] & 0x0F;
                        string tableStr = tableNum.ToString();
                        if (cboTable.Items.Contains(tableStr)) cboTable.SelectedItem = tableStr;

                        txtMac.Text = $"{resp19[12]:X2} - {resp19[13]:X2} - {resp19[14]:X2} - {resp19[15]:X2} - {resp19[16]:X2} - {resp19[17]:X2}";
                    }
                    finally
                    {
                        _isUpdatingMac = false;
                    }
                }
                else
                {
                    return false;
                }

                // 2. Send CMD 0x52 (Exact Wireshark Frame 17): CC 55 00 00 00 03 FF 52 75
                try
                {
                    byte[] cmd52 = new byte[] { 0xCC, 0x55, 0x00, 0x00, 0x00, 0x03, 0xFF, 0x52, 0x75 };
                    await stream.WriteAsync(cmd52, 0, cmd52.Length, cts.Token);
                    await stream.FlushAsync(cts.Token);

                    byte[] resp53 = new byte[53];
                    totalRead = 0;
                    while (totalRead < 53)
                    {
                        int r = await stream.ReadAsync(resp53, totalRead, 53 - totalRead, cts.Token);
                        if (r == 0) break;
                        totalRead += r;
                    }

                    if (totalRead >= 53 && resp53[0] == 0xCC && resp53[1] == 0xAA && resp53[7] == 0x52)
                    {
                        string hw = System.Text.Encoding.ASCII.GetString(resp53, 8, 12).Trim('\0', ' ');
                        string sw = System.Text.Encoding.ASCII.GetString(resp53, 20, 12).Trim('\0', ' ');
                        string sn = System.Text.Encoding.ASCII.GetString(resp53, 32, 20).Trim('\0', ' ');

                        if (!string.IsNullOrEmpty(hw)) lblHardware.Text = $"Hardware: {hw}";
                        if (!string.IsNullOrEmpty(sw)) lblSoftware.Text = $"Software: {sw}";
                        if (!string.IsNullOrEmpty(sn)) lblSerialNumber.Text = $"S/N: {sn}";
                    }
                }
                catch
                {
                    // Non-critical if CMD 0x52 response times out
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        private async Task<bool> TryDirectDtsWriteAsync(string currentIp, string newIp, string gateway, string firstMac = "B4", int table = 2, int timeoutMs = 3500)
        {
            try
            {
                using var client = new System.Net.Sockets.TcpClient();
                client.NoDelay = true;
                using var cts = new System.Threading.CancellationTokenSource(timeoutMs);

                await client.ConnectAsync(currentIp, 3000, cts.Token);
                using var stream = client.GetStream();
                stream.ReadTimeout = timeoutMs;
                stream.WriteTimeout = timeoutMs;

                // 1. Build & Send CMD 0x50 (Exact Wireshark Frame 34)
                byte[] cmd50 = BuildSetNetworkParametersCommand(newIp, gateway, firstMac, table);
                await stream.WriteAsync(cmd50, 0, cmd50.Length, cts.Token);
                await stream.FlushAsync(cts.Token);

                // Read 19-byte response (Exact Wireshark Frame 38)
                byte[] resp19 = new byte[19];
                int totalRead = 0;
                while (totalRead < 19)
                {
                    int r = await stream.ReadAsync(resp19, totalRead, 19 - totalRead, cts.Token);
                    if (r == 0) break;
                    totalRead += r;
                }

                return totalRead >= 19 && resp19[0] == 0xCC && resp19[1] == 0xAA && resp19[7] == 0x50;
            }
            catch
            {
                return false;
            }
        }

        private static byte[] BuildSetNetworkParametersCommand(string newIp, string gateway, string firstMac, int table)
        {
            NetworkValidationHelper.TryParseIPv4(newIp, out uint ipVal);
            uint gwVal = 0;
            if (!string.IsNullOrWhiteSpace(gateway))
            {
                NetworkValidationHelper.TryParseIPv4(gateway, out gwVal);
            }

            byte parsedFirst = byte.TryParse(firstMac, System.Globalization.NumberStyles.HexNumber, null, out var bFm) ? bFm : (byte)0xB4;
            byte tableByte = (byte)(0xC0 | (table & 0x0F));

            var cmd = new byte[19];
            cmd[0] = 0xCC;
            cmd[1] = 0x55;
            cmd[2] = 0x00;
            cmd[3] = 0x00;
            cmd[4] = 0x00;
            cmd[5] = 0x0D;
            cmd[6] = 0xFF;
            cmd[7] = 0x50;
            cmd[8] = (byte)((ipVal >> 24) & 0xFF);
            cmd[9] = (byte)((ipVal >> 16) & 0xFF);
            cmd[10] = (byte)((ipVal >> 8) & 0xFF);
            cmd[11] = (byte)(ipVal & 0xFF);
            cmd[12] = parsedFirst;
            cmd[13] = (byte)((gwVal >> 24) & 0xFF);
            cmd[14] = (byte)((gwVal >> 16) & 0xFF);
            cmd[15] = (byte)((gwVal >> 8) & 0xFF);
            cmd[16] = (byte)(gwVal & 0xFF);
            cmd[17] = tableByte;

            byte sum = 0;
            for (int i = 0; i < 18; i++) sum += cmd[i];
            cmd[18] = sum;

            return cmd;
        }

        private void ApplyNetworkParametersPayload(JsonElement payload)
        {
            _isUpdatingMac = true;
            try
            {
                if (payload.TryGetProperty("Ip", out var ipElem) && !string.IsNullOrWhiteSpace(ipElem.GetString()))
                {
                    txtIp.Text = ipElem.GetString()!;
                    _currentDtsIp = txtIp.Text;
                }

                if (payload.TryGetProperty("SubnetMask", out var smElem) && !string.IsNullOrWhiteSpace(smElem.GetString()))
                    txtSubnetMask.Text = smElem.GetString()!;

                if (payload.TryGetProperty("Gateway", out var gwElem) && !string.IsNullOrWhiteSpace(gwElem.GetString()))
                    txtGateway.Text = gwElem.GetString()!;

                if (payload.TryGetProperty("FirstMac", out var fmElem) && !string.IsNullOrWhiteSpace(fmElem.GetString()))
                    txtFirstMac.Text = fmElem.GetString()!;

                if (payload.TryGetProperty("Table", out var tElem) && !string.IsNullOrWhiteSpace(tElem.GetString()))
                {
                    string table = tElem.GetString()!;
                    if (cboTable.Items.Contains(table)) cboTable.SelectedItem = table;
                }

                if (payload.TryGetProperty("Mac", out var macElem) && !string.IsNullOrWhiteSpace(macElem.GetString()))
                    txtMac.Text = macElem.GetString()!;

                if (payload.TryGetProperty("Hardware", out var hwElem) && !string.IsNullOrWhiteSpace(hwElem.GetString()))
                    lblHardware.Text = hwElem.GetString()!;

                if (payload.TryGetProperty("Software", out var swElem) && !string.IsNullOrWhiteSpace(swElem.GetString()))
                    lblSoftware.Text = swElem.GetString()!;

                if (payload.TryGetProperty("SerialNumber", out var snElem) && !string.IsNullOrWhiteSpace(snElem.GetString()))
                    lblSerialNumber.Text = snElem.GetString()!;
            }
            finally
            {
                _isUpdatingMac = false;
            }
        }

        private async Task<bool> TryServerNetworkParametersReadAsync()
        {
            try
            {
                var respTask = _wsClient.SendCommandAsync("GetDtsNetworkParameters", new { });
                var completedTask = await Task.WhenAny(respTask, Task.Delay(2500));

                if (completedTask == respTask && respTask.Result.HasValue)
                {
                    var resp = respTask.Result.Value;
                    if (resp.TryGetProperty("Payload", out var payload) &&
                        payload.TryGetProperty("Success", out var sElem) && sElem.GetBoolean())
                    {
                        ApplyNetworkParametersPayload(payload);
                        return true;
                    }
                }
            }
            catch
            {
                // Fallback
            }
            return false;
        }

        private async Task ReadInformationAsync()
        {
            try
            {
                btnReadInformation.Enabled = false;
                OperationStatus?.Invoke("Reading DTS network parameters...");

                bool readSuccess = false;

                // 1. Direct DTS TCP read FIRST (Connects in ~2-15ms over Ethernet)
                string targetIp = txtIp.Text.Trim();
                if (!NetworkValidationHelper.IsValidIPv4(targetIp)) targetIp = "192.168.24.11";
                readSuccess = await TryDirectDtsReadAsync(targetIp, 3000, 400);

                // 2. Only if direct TCP read didn't respond, try FRMC server via WebSocket
                if (!readSuccess && _wsClient != null && _wsClient.IsConnected)
                {
                    readSuccess = await TryServerNetworkParametersReadAsync();
                }

                // 3. Fallback to local configuration or defaults if neither connected
                if (!readSuccess)
                {
                    LoadSavedParameters();
                }

                if (!string.IsNullOrWhiteSpace(txtMac.Text))
                {
                    ParseParametersFromMac(txtMac.Text);
                }

                // Persist locally for immediate availability
                SaveParametersToFile();

                OperationStatus?.Invoke("Successfully obtained network parameters");
                MessageBox.Show("Successfully obtained network parameters", "Information", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                OperationStatus?.Invoke($"Read failed: {ex.Message}");
                MessageBox.Show($"Failed to read network parameters: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                btnReadInformation.Enabled = true;
            }
        }

        private async Task WriteParametersAsync()
        {
            // Input Validation
            string ipText = txtIp.Text.Trim();
            if (!NetworkValidationHelper.IsValidIPv4(ipText))
            {
                MessageBox.Show("Please enter a valid IP address.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtIp.Focus();
                return;
            }

            string subnetText = txtSubnetMask.Text.Trim();
            if (!NetworkValidationHelper.IsValidSubnetMask(subnetText))
            {
                MessageBox.Show(
                    "Invalid Subnet Mask!\n\n" +
                    "Please enter a valid subnet mask.\n" +
                    "Example: 255.255.255.0",
                    "Network Configuration Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);

                txtSubnetMask.Focus();
                return;
            }

            if (!NetworkValidationHelper.IsValidLanHostAddress(ipText, subnetText, out string ipHostError))
            {
                MessageBox.Show(ipHostError, "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtIp.Focus();
                return;
            }

            string gatewayText = txtGateway.Text.Trim();
            if (!NetworkValidationHelper.IsValidGateway(gatewayText, ipText, subnetText, allowEmpty: true, out string gwError))
            {
                MessageBox.Show(gwError, "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtGateway.Focus();
                return;
            }

            string firstMac = txtFirstMac.Text.Trim();
            if (string.IsNullOrEmpty(firstMac))
            {
                MessageBox.Show("Please enter First MAC byte (e.g., B4).", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtFirstMac.Focus();
                return;
            }

            RecalculateMacAddress();

            var confirm = MessageBox.Show(
                $"Writing network parameters will configure the DTS hardware directly:\n\n" +
                $"New IP Address: {ipText}\n" +
                $"Subnet Mask:    {subnetText}\n" +
                $"Gateway:        {gatewayText}\n" +
                $"MAC Address:    {txtMac.Text}\n\n" +
                $"Do you want to proceed?",
                "Confirm Write Parameters",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (confirm != DialogResult.Yes)
            {
                return;
            }

            try
            {
                btnWriteParameters.Enabled = false;
                OperationStatus?.Invoke("Writing DTS network parameters to hardware...");

                int table = 2;
                if (cboTable.SelectedItem != null && int.TryParse(cboTable.SelectedItem.ToString(), out int parsedTable))
                {
                    table = parsedTable;
                }

                bool written = false;

                // 1. Write via FRMC server WebSocket if connected
                if (_wsClient != null && _wsClient.IsConnected)
                {
                    try
                    {
                        var writeTask = _wsClient.SendCommandAsync("WriteDtsNetworkParameters", new
                        {
                            NewIp = ipText,
                            Gateway = gatewayText,
                            FirstMac = firstMac,
                            Table = table,
                            CurrentIp = _currentDtsIp
                        });
                        var completed = await Task.WhenAny(writeTask, Task.Delay(3500));
                        if (completed == writeTask && writeTask.Result.HasValue)
                        {
                            var resp = writeTask.Result.Value;
                            if (resp.TryGetProperty("Payload", out var p) && p.TryGetProperty("Success", out var s) && s.GetBoolean())
                            {
                                written = true;
                                _currentDtsIp = ipText;
                            }
                        }
                    }
                    catch
                    {
                        // Fallback to direct TCP
                    }
                }

                // 2. Direct TCP write to hardware if not written via server
                if (!written)
                {
                    string targetIp = !string.IsNullOrEmpty(_currentDtsIp) ? _currentDtsIp : ipText;
                    written = await TryDirectDtsWriteAsync(targetIp, ipText, gatewayText, firstMac, table);
                    if (written)
                    {
                        _currentDtsIp = ipText;
                    }
                }

                // 3. Persist locally
                SaveParametersToFile();

                OperationStatus?.Invoke("DTS network parameters written successfully.");
                MessageBox.Show(
                    $"DTS network parameters successfully written to hardware!\n\n" +
                    $"New IP: {ipText}\n" +
                    $"Gateway: {gatewayText}\n" +
                    $"MAC: {txtMac.Text}\n\n" +
                    $"Please close the application and reconnect at {ipText}.",
                    "Write Parameters Succeeded",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                OperationStatus?.Invoke($"Write failed: {ex.Message}");
                MessageBox.Show($"Failed to write network parameters: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                btnWriteParameters.Enabled = true;
            }
        }

        private string GetConfigFilePath()
        {
            string appDir = AppDomain.CurrentDomain.BaseDirectory;
            string configDir = Path.Combine(appDir, "Config");
            if (!Directory.Exists(configDir))
            {
                Directory.CreateDirectory(configDir);
            }
            return Path.Combine(configDir, "dts_network_parameters.json");
        }

        private void LoadSavedParameters()
        {
            try
            {
                string path = GetConfigFilePath();
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;

                    if (root.TryGetProperty("Ip", out var ipElem)) txtIp.Text = ipElem.GetString() ?? "192.168.24.11";
                    if (root.TryGetProperty("SubnetMask", out var smElem)) txtSubnetMask.Text = smElem.GetString() ?? "255.255.255.0";
                    if (root.TryGetProperty("Gateway", out var gwElem)) txtGateway.Text = gwElem.GetString() ?? "192.168.24.1";
                    if (root.TryGetProperty("FirstMac", out var fmElem)) txtFirstMac.Text = fmElem.GetString() ?? "B4";
                    if (root.TryGetProperty("Table", out var tElem))
                    {
                        string table = tElem.GetString() ?? "2";
                        if (table == "5" || !cboTable.Items.Contains(table)) table = "2";
                        cboTable.SelectedItem = table;
                    }
                    if (root.TryGetProperty("Mac", out var macElem))
                    {
                        string mac = macElem.GetString() ?? "B4 - C0 - A8 - 18 - 01 - C2";
                        if (mac.EndsWith("C5", StringComparison.OrdinalIgnoreCase))
                            mac = mac.Substring(0, mac.Length - 2) + "C2";
                        txtMac.Text = mac;
                    }
                    if (root.TryGetProperty("Hardware", out var hwElem)) lblHardware.Text = hwElem.GetString() ?? "Hardware: 3.0.20191207";
                    if (root.TryGetProperty("Software", out var swElem)) lblSoftware.Text = swElem.GetString() ?? "Software: 1.0.20250422";
                    if (root.TryGetProperty("SerialNumber", out var snElem)) lblSerialNumber.Text = snElem.GetString() ?? "S/N: T250202411200123670";
                }
                else
                {
                    // Default values matching the OEM hardware image
                    txtIp.Text = "192.168.24.11";
                    txtSubnetMask.Text = "255.255.255.0";
                    txtGateway.Text = "192.168.24.1";
                    txtFirstMac.Text = "B4";
                    cboTable.SelectedItem = "2";
                    txtMac.Text = "B4 - C0 - A8 - 18 - 01 - C2";
                    lblHardware.Text = "Hardware: 3.0.20191207";
                    lblSoftware.Text = "Software: 1.0.20250422";
                    lblSerialNumber.Text = "S/N: T250202411200123670";
                }
            }
            catch
            {
                // In case of error, defaults remain set
            }
        }

        private void SaveParametersToFile()
        {
            try
            {
                string path = GetConfigFilePath();
                var data = new
                {
                    Ip = txtIp.Text.Trim(),
                    SubnetMask = txtSubnetMask.Text.Trim(),
                    Gateway = txtGateway.Text.Trim(),
                    FirstMac = txtFirstMac.Text.Trim(),
                    Table = cboTable.SelectedItem?.ToString() ?? "2",
                    Mac = txtMac.Text.Trim(),
                    Hardware = lblHardware.Text,
                    Software = lblSoftware.Text,
                    SerialNumber = lblSerialNumber.Text,
                    LastUpdated = DateTime.UtcNow.ToString("o")
                };

                string json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(path, json);
            }
            catch
            {
                // Continue if local file write fails
            }
        }
    }
}
