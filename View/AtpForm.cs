using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using FRCM.Models;
using FRCM.Services;

namespace FRCM.View
{
    public partial class AtpForm : Form
    {
        private DataGridView dgvAtpTable = null!;
        private Button btnRunAll = null!;
        private Button btnTogglePeriodic = null!;
        private Button btnClear = null!;
        private Button btnExport = null!;
        private Button btnClose = null!;
        private ComboBox cboMcuPort = null!;
        private ComboBox cboMcuBaud = null!;
        private Button btnConnectMcu = null!;
        private Label lblMcuStatus = null!;
        private ComboBox cboPortCount = null!;
        private readonly double _tolerance = 2.0;
        private bool _isPeriodicRunning = false;

        // Number of PT100 ports shown in the table (dropdown offers 0-50, higher values can be typed)
        private const int PortCountDropdownMax = 50;
        private const int PortCountMax = 255; // Sensor ID is a single byte in the MCU protocol
        private int _portCount = 0;

        private readonly IConfigurationService? _configurationService;
        private readonly ITemperatureDataService? _temperatureDataService;
        private readonly ChannelClient? _channelClient;
        private readonly ISensorCommunicationService _sensorCommService;

        private static readonly Color DisabledCellBg = Color.FromArgb(245, 246, 248);
        private static readonly Color DisabledCellFg = Color.FromArgb(160, 165, 175);
        private static readonly Color PassColor = Color.FromArgb(40, 167, 69);
        private static readonly Color FailColor = Color.FromArgb(220, 53, 69);

        public AtpForm(
            IConfigurationService? configurationService = null,
            ITemperatureDataService? temperatureDataService = null,
            ChannelClient? channelClient = null,
            ISensorCommunicationService? sensorCommService = null)
        {
            _configurationService = configurationService;
            _temperatureDataService = temperatureDataService;
            _channelClient = channelClient;
            _sensorCommService = sensorCommService ?? new SensorCommunicationService(enableSimulation: false);

            InitializeComponent();
            InitializeLayout();
            WireUpEvents();

            this.FormClosing += async (s, e) =>
            {
                if (_isPeriodicRunning)
                {
                    await _sensorCommService.StopPeriodicAsync();
                }
                await _sensorCommService.DisconnectAsync();
            };

            this.Load += (s, e) =>
            {
                FontSizeHelper.UpdateControlRecursive(this, FontSizeHelper.CurrentMultiplier);
                InitializeFixedPortRows();
            };
        }

        private void InitializeComponent()
        {
            this.Text = "ATP – Acceptance Test Procedure";
            this.Size = new Size(1250, 620);
            this.MinimumSize = new Size(950, 440);
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Color.FromArgb(248, 249, 250);
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        }

        private List<string> GetConfiguredChannels()
        {
            var list = new List<string>();
            if (_configurationService != null)
            {
                var chDict = _configurationService.GetChannels();
                if (chDict != null && chDict.Count > 0)
                {
                    // Filter for only enabled channels
                    var enabledChannels = chDict
                        .Where(c => c.Value != null && c.Value.IsEnabled)
                        .OrderBy(c => c.Value.ChannelId)
                        .ToList();

                    // If enabled channels exist, use them; otherwise fallback to all configured channels
                    var source = enabledChannels.Count > 0
                        ? enabledChannels
                        : chDict.OrderBy(c => c.Value?.ChannelId ?? 0).ToList();

                    foreach (var kvp in source)
                    {
                        list.Add(kvp.Key);
                    }
                }
            }

            if (list.Count == 0)
            {
                for (int i = 1; i <= 8; i++) list.Add($"Channel {i}");
            }
            return list;
        }

        private List<string> GetZonesForChannel(string channelKey)
        {
            if (_configurationService == null)
                return BuildDefaultZoneList();

            var zoneDict = _configurationService.GetZones();
            if (zoneDict == null || !zoneDict.TryGetValue(channelKey, out var zones) || zones == null || zones.Count == 0)
                return BuildDefaultZoneList();

            return ExtractZoneNames(zones);
        }

        private List<string> GetAllConfiguredZones()
        {
            var set = new HashSet<string>();
            if (_configurationService != null)
            {
                var zoneDict = _configurationService.GetZones();
                var chDict = _configurationService.GetChannels();
                if (zoneDict != null)
                {
                    foreach (var kvp in zoneDict)
                    {
                        AddConfiguredChannelZones(set, chDict, kvp.Key, kvp.Value);
                    }
                }
            }

            return set.Count > 0 ? set.ToList() : BuildDefaultZoneList();
        }

        private static void AddConfiguredChannelZones(
            HashSet<string> set,
            IReadOnlyDictionary<string, ChannelConfigurationInfo>? chDict,
            string channelKey,
            List<ZoneInfo>? zones)
        {
            if (zones == null)
                return;

            if (chDict != null && chDict.TryGetValue(channelKey, out var chCfg) && !chCfg.IsEnabled)
                return;

            foreach (var name in ExtractZoneNames(zones))
            {
                set.Add(name);
            }
        }

        private static List<string> ExtractZoneNames(List<ZoneInfo> zones)
        {
            var enabledZones = zones.Where(z => z.Enabled).ToList();
            var source = enabledZones.Count > 0 ? enabledZones : zones;
            return source
                .Select(z => !string.IsNullOrWhiteSpace(z.Name) ? z.Name : $"Zone {z.ZoneId}")
                .ToList();
        }

        private static List<string> BuildDefaultZoneList()
        {
            var list = new List<string>(10);
            for (int z = 1; z <= 10; z++)
                list.Add($"Zone {z}");
            return list;
        }

        private void InitializeLayout()
        {
            var mainContainer = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(16, 18, 16, 14),
                BackColor = Color.FromArgb(248, 249, 250)
            };
            mainContainer.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // Header Section
            mainContainer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));     // Center DataGridView Table
            mainContainer.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));     // Bottom Action Buttons

            // 1. Header Section
            var pnlHeader = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 14),
                WrapContents = false
            };

            var lblTitle = new Label
            {
                Text = "Test Records",
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                ForeColor = Color.FromArgb(33, 37, 41),
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 3)
            };

            var lblSubtitle = new Label
            {
                Text = "Configure the Port, Channel, Zone, and Distance Point. Click 'Run Test' to obtain temperature readings and evaluate status.",
                Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
                ForeColor = Color.FromArgb(108, 117, 125),
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 8)
            };

            // Microcontroller Port Connection Toolbar
            var pnlConnectBar = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(0, 2, 0, 0)
            };

            var lblMcuPort = new Label
            {
                Text = "MCU Port:",
                AutoSize = true,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(33, 37, 41),
                Margin = new Padding(0, 6, 6, 0)
            };

            cboMcuPort = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 100,
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                Margin = new Padding(0, 2, 12, 0)
            };
            RefreshMcuPorts();
            cboMcuPort.DropDown += (s, e) => RefreshMcuPorts();

            var lblBaud = new Label
            {
                Text = "Baud:",
                AutoSize = true,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(33, 37, 41),
                Margin = new Padding(0, 6, 6, 0)
            };

            cboMcuBaud = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 95,
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                Margin = new Padding(0, 2, 12, 0)
            };
            cboMcuBaud.Items.AddRange(new object[] { "9600", "19200", "38400", "57600", "115200" });
            cboMcuBaud.SelectedItem = "115200";

            btnConnectMcu = new Button
            {
                Text = "Connect",
                Width = 90,
                Height = 27,
                BackColor = Color.FromArgb(0, 122, 255),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 1, 14, 0),
                Cursor = Cursors.Hand
            };
            btnConnectMcu.FlatAppearance.BorderSize = 0;

            lblMcuStatus = new Label
            {
                Text = "🔴 Disconnected",
                AutoSize = true,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(220, 53, 69),
                Margin = new Padding(0, 6, 24, 0)
            };

            var lblPortCount = new Label
            {
                Text = "No. of Ports:",
                AutoSize = true,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(33, 37, 41),
                Margin = new Padding(0, 6, 6, 0)
            };

            // Editable dropdown: pick 0-50 from the list, or type a higher number and press Enter
            cboPortCount = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDown,
                Width = 70,
                MaxDropDownItems = 15,
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                Margin = new Padding(0, 2, 0, 0)
            };
            for (int i = 0; i <= PortCountDropdownMax; i++) cboPortCount.Items.Add(i.ToString());
            cboPortCount.SelectedIndex = 0;

            pnlConnectBar.Controls.Add(lblMcuPort);
            pnlConnectBar.Controls.Add(cboMcuPort);
            pnlConnectBar.Controls.Add(lblBaud);
            pnlConnectBar.Controls.Add(cboMcuBaud);
            pnlConnectBar.Controls.Add(btnConnectMcu);
            pnlConnectBar.Controls.Add(lblMcuStatus);
            pnlConnectBar.Controls.Add(lblPortCount);
            pnlConnectBar.Controls.Add(cboPortCount);

            pnlHeader.Controls.Add(lblTitle);
            pnlHeader.Controls.Add(lblSubtitle);
            pnlHeader.Controls.Add(pnlConnectBar);
            mainContainer.Controls.Add(pnlHeader, 0, 0);

            // 2. Tabular Column DataGridView
            dgvAtpTable = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode = DataGridViewSelectionMode.RowHeaderSelect,
                MultiSelect = false,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                GridColor = Color.FromArgb(222, 226, 230),
                RowHeadersVisible = true,
                RowHeadersWidth = 48,
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                ForeColor = Color.FromArgb(33, 37, 41),
                EnableHeadersVisualStyles = false,
                Margin = new Padding(0, 0, 0, 12)
            };

            dgvAtpTable.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(241, 243, 245);
            dgvAtpTable.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(33, 37, 41);
            dgvAtpTable.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            dgvAtpTable.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            dgvAtpTable.ColumnHeadersHeight = 36;
            dgvAtpTable.RowTemplate.Height = 32;
            dgvAtpTable.TopLeftHeaderCell.Value = "#";

            // 1. Port Column (Fixed Port 1, Port 2, Port 3)
            var colPort = new DataGridViewTextBoxColumn
            {
                Name = "colPort",
                HeaderText = "Port",
                FillWeight = 60,
                ReadOnly = true
            };

            // 2. Channel ComboBox Column
            var colChannelId = new DataGridViewComboBoxColumn
            {
                Name = "colChannelId",
                HeaderText = "Channel",
                FillWeight = 60,
                FlatStyle = FlatStyle.Flat,
                DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox
            };
            var configuredChannels = GetConfiguredChannels();
            foreach (var ch in configuredChannels) colChannelId.Items.Add(ch);

            // 3. Zone ComboBox Column
            var colZoneId = new DataGridViewComboBoxColumn
            {
                Name = "colZoneId",
                HeaderText = "Zone",
                FillWeight = 60,
                FlatStyle = FlatStyle.Flat,
                DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox
            };
            var allZones = GetAllConfiguredZones();
            foreach (var z in allZones) colZoneId.Items.Add(z);

            // 4. Start (m) Column (from database, ReadOnly)
            var colStart = new DataGridViewTextBoxColumn
            {
                Name = "colStart",
                HeaderText = "Start (m)",
                FillWeight = 50,
                ReadOnly = true
            };

            // 5. End (m) Column (from database, ReadOnly)
            var colEnd = new DataGridViewTextBoxColumn
            {
                Name = "colEnd",
                HeaderText = "End (m)",
                FillWeight = 50,
                ReadOnly = true
            };

            // 6. Distance Point (m) Column (user configurable)
            var colDistance = new DataGridViewTextBoxColumn
            {
                Name = "colDistance",
                HeaderText = "Distance Point (m)",
                FillWeight = 75
            };

            // 7. Microcontroller Temp Column (populated upon test run)
            var colMicroTemp = new DataGridViewTextBoxColumn
            {
                Name = "colMicroTemp",
                HeaderText = "MC Temp (°C)",
                FillWeight = 65,
                ReadOnly = true
            };

            // 8. Fibre Temp Column (populated upon test run)
            var colFibreTemp = new DataGridViewTextBoxColumn
            {
                Name = "colFibreTemp",
                HeaderText = "Fibre Temp (°C)",
                FillWeight = 65,
                ReadOnly = true
            };

            // 9. Difference Column (Calculated)
            var colDiff = new DataGridViewTextBoxColumn
            {
                Name = "colDifference",
                HeaderText = "Diff (°C)",
                FillWeight = 55,
                ReadOnly = true
            };

            // 10. Status Column (Calculated PASS/FAIL)
            var colPassFail = new DataGridViewTextBoxColumn
            {
                Name = "colPassFail",
                HeaderText = "Status",
                FillWeight = 55,
                ReadOnly = true
            };

            // 11. Action Button Column ("Run Test")
            var colAction = new DataGridViewButtonColumn
            {
                Name = "colAction",
                HeaderText = "Action",
                Text = "Run Test",
                UseColumnTextForButtonValue = true,
                FillWeight = 60,
                FlatStyle = FlatStyle.Standard
            };

            dgvAtpTable.Columns.AddRange(new DataGridViewColumn[]
            {
                colPort,
                colChannelId,
                colZoneId,
                colStart,
                colEnd,
                colDistance,
                colMicroTemp,
                colFibreTemp,
                colDiff,
                colPassFail,
                colAction
            });

            // Center Alignments
            foreach (DataGridViewColumn col in dgvAtpTable.Columns)
            {
                col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            }

            mainContainer.Controls.Add(dgvAtpTable, 0, 1);

            // 3. Bottom Action Bar
            var pnlBottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Padding(0)
            };

            btnClose = new Button
            {
                Text = "Close",
                Width = 90,
                Height = 34,
                UseVisualStyleBackColor = true,
                Margin = new Padding(10, 0, 0, 0),
                Cursor = Cursors.Hand
            };

            btnExport = new Button
            {
                Text = "Export PDF",
                Width = 110,
                Height = 34,
                UseVisualStyleBackColor = true,
                Margin = new Padding(10, 0, 0, 0),
                Cursor = Cursors.Hand
            };

            btnClear = new Button
            {
                Text = "Clear Table",
                Width = 105,
                Height = 34,
                UseVisualStyleBackColor = true,
                Margin = new Padding(10, 0, 0, 0),
                Cursor = Cursors.Hand
            };

            btnRunAll = new Button
            {
                Text = "Run All Tests",
                Width = 120,
                Height = 34,
                BackColor = Color.FromArgb(0, 122, 255),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(10, 0, 0, 0),
                Cursor = Cursors.Hand
            };
            btnRunAll.FlatAppearance.BorderSize = 0;

            btnTogglePeriodic = new Button
            {
                Text = "Start Periodic",
                Width = 125,
                Height = 34,
                BackColor = Color.FromArgb(40, 167, 69),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 0, 0),
                Cursor = Cursors.Hand
            };
            btnTogglePeriodic.FlatAppearance.BorderSize = 0;

            pnlBottom.Controls.Add(btnClose);
            pnlBottom.Controls.Add(btnExport);
            pnlBottom.Controls.Add(btnClear);
            pnlBottom.Controls.Add(btnRunAll);
            pnlBottom.Controls.Add(btnTogglePeriodic);

            mainContainer.Controls.Add(pnlBottom, 0, 2);

            this.Controls.Add(mainContainer);
        }

        private void WireUpEvents()
        {
            dgvAtpTable.CellValueChanged += DgvAtpTable_CellValueChanged;
            dgvAtpTable.DefaultValuesNeeded += DgvAtpTable_DefaultValuesNeeded;
            dgvAtpTable.RowPostPaint += DgvAtpTable_RowPostPaint;
            dgvAtpTable.CellContentClick += DgvAtpTable_CellContentClick;
            dgvAtpTable.DataError += (_, e) => { e.ThrowException = false; };
            dgvAtpTable.CellEnter += DgvAtpTable_CellEnter;

            btnConnectMcu.Click += BtnConnectMcu_Click;
            btnRunAll.Click += async (_, _) => await RunAllTestsAsync();
            btnTogglePeriodic.Click += async (_, _) => await TogglePeriodicMonitoringAsync();
            btnClear.Click += (_, _) => ClearTable();
            btnExport.Click += (_, _) => ExportToPdf();
            btnClose.Click += (_, _) => this.Close();

            cboPortCount.SelectedIndexChanged += (_, _) => ApplyPortCount();
            cboPortCount.Leave += (_, _) => ApplyPortCount();
            cboPortCount.KeyDown += CboPortCount_KeyDown;
        }

        private void DgvAtpTable_CellEnter(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= dgvAtpTable.Rows.Count)
                return;

            var row = dgvAtpTable.Rows[e.RowIndex];
            if (row.IsNewRow || row.Cells["colZoneId"] is not DataGridViewComboBoxCell zoneCell)
                return;

            string ch = row.Cells["colChannelId"].Value?.ToString() ?? "";
            var zones = GetZonesForChannel(ch);
            if (zoneCell.Items.Count == zones.Count)
                return;

            zoneCell.Items.Clear();
            foreach (var z in zones) zoneCell.Items.Add(z);
        }

        private async void BtnConnectMcu_Click(object? sender, EventArgs e)
        {
            if (_sensorCommService.IsConnected)
            {
                await _sensorCommService.DisconnectAsync();
                UpdateMcuConnectionUi(connected: false);
                return;
            }

            string selectedPort = cboMcuPort.SelectedItem?.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(selectedPort))
            {
                MessageBox.Show("Please select a valid COM port.", "Port Selection", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int.TryParse(cboMcuBaud.SelectedItem?.ToString(), out int baud);
            if (baud <= 0) baud = 115200;

            btnConnectMcu.Enabled = false;
            btnConnectMcu.Text = "Connecting...";

            bool connected = await _sensorCommService.ConnectAsync(selectedPort, baud);
            btnConnectMcu.Enabled = true;
            UpdateMcuConnectionUi(connected);

            if (!connected)
            {
                MessageBox.Show($"Failed to connect to {selectedPort}.\n\nPlease ensure the device/simulator is plugged into {selectedPort} and not open in another application.", "Connection Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void UpdateMcuConnectionUi(bool connected)
        {
            if (connected)
            {
                btnConnectMcu.Text = "Disconnect";
                btnConnectMcu.BackColor = Color.FromArgb(108, 117, 125);
                lblMcuStatus.Text = $"🟢 Connected ({_sensorCommService.ConnectedPort})";
                lblMcuStatus.ForeColor = Color.FromArgb(40, 167, 69);
                cboMcuPort.Enabled = false;
                cboMcuBaud.Enabled = false;
            }
            else
            {
                btnConnectMcu.Text = "Connect";
                btnConnectMcu.BackColor = Color.FromArgb(0, 122, 255);
                lblMcuStatus.Text = "🔴 Disconnected";
                lblMcuStatus.ForeColor = Color.FromArgb(220, 53, 69);
                cboMcuPort.Enabled = true;
                cboMcuBaud.Enabled = true;
            }
        }

        private void CboPortCount_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter)
                return;

            ApplyPortCount();
            e.Handled = true;
            e.SuppressKeyPress = true;
        }

        /// <summary>
        /// Reads the "No. of Ports" box and rebuilds the table with that many port rows.
        /// </summary>
        private void ApplyPortCount()
        {
            string text = cboPortCount.Text.Trim();
            if (!int.TryParse(text, out int count) || count < 0 || count > PortCountMax)
            {
                MessageBox.Show($"Please enter a number of ports between 0 and {PortCountMax}.", "Invalid Port Count", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                cboPortCount.Text = _portCount.ToString();
                return;
            }

            if (count == _portCount) return;

            if (_isPeriodicRunning)
            {
                MessageBox.Show("Please stop periodic monitoring before changing the number of ports.", "Periodic Running", MessageBoxButtons.OK, MessageBoxIcon.Information);
                cboPortCount.Text = _portCount.ToString();
                return;
            }

            _portCount = count;
            InitializeFixedPortRows();
        }

        private void RefreshMcuPorts()
        {
            try
            {
                string? current = cboMcuPort.SelectedItem?.ToString();
                cboMcuPort.Items.Clear();
                var ports = System.IO.Ports.SerialPort.GetPortNames();
                foreach (var p in ports) cboMcuPort.Items.Add(p);
                if (cboMcuPort.Items.Count > 0)
                {
                    if (!string.IsNullOrEmpty(current) && cboMcuPort.Items.Contains(current))
                    {
                        cboMcuPort.SelectedItem = current;
                    }
                    else
                    {
                        cboMcuPort.SelectedIndex = 0;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ATP] Error refreshing MCU ports: {ex.Message}");
            }
        }

        private void InitializeFixedPortRows()
        {
            try
            {
                dgvAtpTable.Rows.Clear();

                var channels = GetConfiguredChannels();
                string defaultChannel = channels.Count > 0 ? channels[0] : "Channel 1";
                var zones = GetZonesForChannel(defaultChannel);
                string defaultZone = zones.Count > 0 ? zones[0] : "Zone 1";
                var zoneInfo = GetZoneInfo(defaultChannel, defaultZone);

                // Create one row per PT100 sensor port, as selected in "No. of Ports"
                for (int portId = 1; portId <= _portCount; portId++)
                {
                    int rowIdx = dgvAtpTable.Rows.Add();
                    var row = dgvAtpTable.Rows[rowIdx];

                    row.Cells["colPort"].Value = $"Port {portId}";
                    row.Cells["colChannelId"].Value = defaultChannel;
                    row.Cells["colZoneId"].Value = defaultZone;

                    if (zoneInfo != null)
                    {
                        row.Cells["colStart"].Value = zoneInfo.StartPoint.ToString("0.##");
                        row.Cells["colEnd"].Value = zoneInfo.EndPoint.ToString("0.##");
                        row.Cells["colDistance"].ToolTipText = $"Enter point between {zoneInfo.StartPoint:0.##}m and {zoneInfo.EndPoint:0.##}m";
                    }
                    else
                    {
                        row.Cells["colStart"].Value = "0";
                        row.Cells["colEnd"].Value = "0";
                    }

                    row.Cells["colDistance"].Value = "";

                    if (row.Cells["colZoneId"] is DataGridViewComboBoxCell zoneCell)
                    {
                        zoneCell.Items.Clear();
                        foreach (var z in zones) zoneCell.Items.Add(z);
                    }

                    SetCellsDisabledState(row, true);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error initializing {_portCount} port rows: {ex.Message}");
            }
        }

        private ZoneInfo? GetZoneInfo(string channelKey, string zoneDisplayName)
        {
            if (_configurationService != null && !string.IsNullOrWhiteSpace(channelKey) && !string.IsNullOrWhiteSpace(zoneDisplayName))
            {
                var zoneDict = _configurationService.GetZones();
                if (zoneDict != null && zoneDict.TryGetValue(channelKey, out var zones) && zones != null)
                {
                    return zones.FirstOrDefault(z =>
                        (!string.IsNullOrWhiteSpace(z.Name) && z.Name.Equals(zoneDisplayName, StringComparison.OrdinalIgnoreCase)) ||
                        $"Zone {z.ZoneId}".Equals(zoneDisplayName, StringComparison.OrdinalIgnoreCase) ||
                        z.ZoneId.ToString() == zoneDisplayName);
                }
            }
            return null;
        }

        private void SetCellsDisabledState(DataGridViewRow row, bool disabled)
        {
            Color bg = disabled ? DisabledCellBg : Color.White;
            Color fg = disabled ? DisabledCellFg : Color.FromArgb(33, 37, 41);

            string[] targetCols = new[] { "colMicroTemp", "colFibreTemp", "colDifference", "colPassFail" };
            foreach (var colName in targetCols)
            {
                if (row.Cells[colName] != null)
                {
                    row.Cells[colName].Style.BackColor = bg;
                    row.Cells[colName].Style.ForeColor = fg;
                    if (disabled && (row.Cells[colName].Value == null || string.IsNullOrWhiteSpace(row.Cells[colName].Value.ToString())))
                    {
                        row.Cells[colName].Value = "--";
                    }
                }
            }
        }

        private void DgvAtpTable_DefaultValuesNeeded(object? sender, DataGridViewRowEventArgs e)
        {
            var channels = GetConfiguredChannels();
            string defaultChannel = channels.Count > 0 ? channels[0] : "Channel 1";
            var zones = GetZonesForChannel(defaultChannel);
            string defaultZone = zones.Count > 0 ? zones[0] : "Zone 1";

            e.Row.Cells["colPort"].Value = "Port 1";
            e.Row.Cells["colChannelId"].Value = defaultChannel;
            e.Row.Cells["colZoneId"].Value = defaultZone;

            // Auto-populate Start (m) and End (m) from database
            var zoneInfo = GetZoneInfo(defaultChannel, defaultZone);
            if (zoneInfo != null)
            {
                e.Row.Cells["colStart"].Value = zoneInfo.StartPoint.ToString("0.##");
                e.Row.Cells["colEnd"].Value = zoneInfo.EndPoint.ToString("0.##");
                e.Row.Cells["colDistance"].ToolTipText = $"Enter point between {zoneInfo.StartPoint:0.##}m and {zoneInfo.EndPoint:0.##}m";
            }
            else
            {
                e.Row.Cells["colStart"].Value = "0";
                e.Row.Cells["colEnd"].Value = "0";
            }

            e.Row.Cells["colDistance"].Value = "";

            // Grey out temperature fields initially
            SetCellsDisabledState(e.Row, true);

            if (e.Row.Cells["colZoneId"] is DataGridViewComboBoxCell zoneCell)
            {
                zoneCell.Items.Clear();
                foreach (var z in zones) zoneCell.Items.Add(z);
            }
        }

        private void DgvAtpTable_RowPostPaint(object? sender, DataGridViewRowPostPaintEventArgs e)
        {
            // Draw row index number in the row header automatically
            string rowIdx = (e.RowIndex + 1).ToString();
            var headerBounds = new Rectangle(e.RowBounds.Left, e.RowBounds.Top, dgvAtpTable.RowHeadersWidth, e.RowBounds.Height);
            TextRenderer.DrawText(
                e.Graphics,
                rowIdx,
                dgvAtpTable.Font,
                headerBounds,
                dgvAtpTable.RowHeadersDefaultCellStyle.ForeColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter
            );
        }

        private async void DgvAtpTable_CellContentClick(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= dgvAtpTable.Rows.Count) return;
            if (dgvAtpTable.Rows[e.RowIndex].IsNewRow) return;

            // Click on "Run Test" button column
            if (e.ColumnIndex == dgvAtpTable.Columns["colAction"]?.Index)
            {
                await RunTestForRowAsync(e.RowIndex);
            }
        }

        private byte ParseSensorId(string? portName)
        {
            if (string.IsNullOrWhiteSpace(portName)) return 1;
            var match = Regex.Match(portName, @"\d+");
            if (match.Success && byte.TryParse(match.Value, out byte id) && id > 0)
            {
                return id;
            }
            return 1;
        }

        private async Task<double?> GetDtsFibreTemperatureAsync(int channelId, string zoneDisplayName, double distancePoint)
        {
            double? pointTemp = TryGetFibreTempFromCache(channelId, distancePoint);
            if (pointTemp.HasValue)
                return pointTemp;

            return await TryGetFibreTempFromZoneStateAsync(channelId, zoneDisplayName, distancePoint);
        }

        private double? TryGetFibreTempFromCache(int channelId, double distancePoint)
        {
            var channelPoints = _temperatureDataService?.GetChannelData(channelId);
            if (channelPoints == null || channelPoints.Length == 0)
                return null;

            return channelPoints.OrderBy(p => Math.Abs(p.Position - distancePoint)).FirstOrDefault()?.Temperature;
        }

        private async Task<double?> TryGetFibreTempFromZoneStateAsync(int channelId, string zoneDisplayName, double distancePoint)
        {
            if (_channelClient == null)
                return null;

            try
            {
                var zoneStates = await _channelClient.GetZoneStateAsync(channelId);
                if (zoneStates == null || zoneStates.Count == 0)
                    return null;

                var matchingZone = zoneStates.FirstOrDefault(z =>
                    (distancePoint >= z.StartPoint && distancePoint <= z.EndPoint) ||
                    (!string.IsNullOrWhiteSpace(z.Name) && z.Name.Equals(zoneDisplayName, StringComparison.OrdinalIgnoreCase)) ||
                    $"Zone {z.ZoneId}".Equals(zoneDisplayName, StringComparison.OrdinalIgnoreCase));

                return matchingZone != null && matchingZone.AverageTemperature > 0
                    ? matchingZone.AverageTemperature
                    : null;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ATP] ChannelClient zone state error: {ex.Message}");
                return null;
            }
        }

        private static int ParseChannelId(string channelText)
        {
            var match = Regex.Match(channelText, @"\d+");
            return match.Success && int.TryParse(match.Value, out int channelId) ? channelId : 1;
        }

        private void ApplyRowComparisonResult(DataGridViewRow row, double mcTemp, double? fibreTempOpt)
        {
            SetCellsDisabledState(row, false);
            row.Cells["colMicroTemp"].Value = mcTemp.ToString("F2");

            if (fibreTempOpt.HasValue)
            {
                ApplyPassFailToRow(row, mcTemp, fibreTempOpt.Value);
                return;
            }

            row.Cells["colFibreTemp"].Value = "NO DATA";
            row.Cells["colDifference"].Value = "--";
            row.Cells["colPassFail"].Value = "NO FIBRE DATA";
            row.Cells["colPassFail"].Style.ForeColor = Color.FromArgb(255, 140, 0);
            row.Cells["colPassFail"].Style.Font = new Font(dgvAtpTable.Font, FontStyle.Bold);
        }

        private void ApplyPassFailToRow(DataGridViewRow row, double microTemp, double fibreTemp)
        {
            double diff = Math.Abs(microTemp - fibreTemp);
            bool isPass = diff <= _tolerance;

            row.Cells["colFibreTemp"].Value = fibreTemp.ToString("F2");
            row.Cells["colDifference"].Value = diff.ToString("F2");
            row.Cells["colPassFail"].Value = isPass ? "PASS" : "FAIL";
            row.Cells["colPassFail"].Style.ForeColor = isPass ? PassColor : FailColor;
            row.Cells["colPassFail"].Style.Font = new Font(dgvAtpTable.Font, FontStyle.Bold);
        }

        private void MarkRowAsError(DataGridViewRow row)
        {
            row.Cells["colMicroTemp"].Value = "--";
            row.Cells["colFibreTemp"].Value = "--";
            row.Cells["colDifference"].Value = "--";
            row.Cells["colPassFail"].Value = "ERROR";
            row.Cells["colPassFail"].Style.ForeColor = FailColor;
            SetCellsDisabledState(row, true);
        }

        private async Task RunTestForRowAsync(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= dgvAtpTable.Rows.Count) return;
            var row = dgvAtpTable.Rows[rowIndex];
            if (row.IsNewRow || !EnsureMcuConnectedForOperation("running tests"))
                return;

            if (!TryValidateRowDistance(row, out string chStr, out string zoneStr, out double distancePoint))
                return;

            row.Cells["colPassFail"].Value = "Reading...";
            row.Cells["colPassFail"].Style.ForeColor = Color.Blue;
            row.Cells["colPassFail"].Style.Font = new Font(dgvAtpTable.Font, FontStyle.Italic);

            try
            {
                string portStr = row.Cells["colPort"].Value?.ToString() ?? "Port 1";
                byte sensorId = ParseSensorId(portStr);

                var readings = await _sensorCommService.RequestTemperaturesAsync(new[] { sensorId });
                var reading = readings.FirstOrDefault(r => r.SensorId == sensorId) ?? readings.FirstOrDefault();
                if (reading == null)
                    throw new InvalidOperationException($"No temperature reading returned for Port {sensorId}.");

                double? fibreTempOpt = await GetDtsFibreTemperatureAsync(ParseChannelId(chStr), zoneStr, distancePoint);
                ApplyRowComparisonResult(row, reading.Temperature, fibreTempOpt);
            }
            catch (Exception ex)
            {
                MarkRowAsError(row);
                MessageBox.Show($"Failed to execute test for Row #{rowIndex + 1}:\n\n{ex.Message}", "Communication Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private bool EnsureMcuConnectedForOperation(string actionDescription)
        {
            if (_sensorCommService.IsConnected)
                return true;

            MessageBox.Show(
                $"Microcontroller is not connected.\n\nPlease select your MCU Port at the top (e.g. COM1, COM2, COM3) and click 'Connect' before {actionDescription}.",
                "Microcontroller Not Connected",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return false;
        }

        private bool TryValidateRowDistance(DataGridViewRow row, out string chStr, out string zoneStr, out double distancePoint)
        {
            chStr = row.Cells["colChannelId"].Value?.ToString() ?? "";
            zoneStr = row.Cells["colZoneId"].Value?.ToString() ?? "";
            string distStr = row.Cells["colDistance"].Value?.ToString()?.Trim() ?? "";

            if (!double.TryParse(distStr, out distancePoint))
            {
                MessageBox.Show("Please configure a valid Distance Point (m) before running the test.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                row.Cells["colDistance"].Style.BackColor = Color.FromArgb(255, 235, 235);
                return false;
            }

            var zoneInfo = GetZoneInfo(chStr, zoneStr);
            if (zoneInfo != null && (distancePoint < zoneInfo.StartPoint || distancePoint > zoneInfo.EndPoint))
            {
                MessageBox.Show($"Distance Point ({distancePoint}m) is outside the selected zone's range ({zoneInfo.StartPoint:0.##}m – {zoneInfo.EndPoint:0.##}m).", "Out of Range", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                row.Cells["colDistance"].Style.BackColor = Color.FromArgb(255, 235, 235);
                return false;
            }

            return true;
        }

        private sealed record AtpBatchRow(
            int RowIndex,
            DataGridViewRow Row,
            byte SensorId,
            int ChannelId,
            string ZoneStr,
            double DistancePoint);

        private async Task RunAllTestsAsync()
        {
            if (!EnsureMcuConnectedForOperation("running tests"))
                return;

            var validRows = CollectValidTestRows();
            if (validRows.Count == 0)
            {
                MessageBox.Show("No valid configured test records found (please configure at least one row with a valid Distance Point).", "Information", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            btnRunAll.Enabled = false;
            btnRunAll.Text = "Running...";

            try
            {
                await ExecuteBatchRowsAsync(validRows);
            }
            catch (Exception ex)
            {
                foreach (var item in validRows) MarkRowAsError(item.Row);
                MessageBox.Show($"Batch test execution failed:\n\n{ex.Message}", "Communication Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                btnRunAll.Enabled = true;
                btnRunAll.Text = "Run All Tests";
            }
        }

        private List<AtpBatchRow> CollectValidTestRows()
        {
            var validRows = new List<AtpBatchRow>();
            for (int i = 0; i < dgvAtpTable.Rows.Count; i++)
            {
                var row = dgvAtpTable.Rows[i];
                if (row.IsNewRow) continue;

                string distStr = row.Cells["colDistance"].Value?.ToString()?.Trim() ?? "";
                if (!double.TryParse(distStr, out double dist)) continue;

                string chStr = row.Cells["colChannelId"].Value?.ToString() ?? "";
                string zoneStr = row.Cells["colZoneId"].Value?.ToString() ?? "";
                string portStr = row.Cells["colPort"].Value?.ToString() ?? "Port 1";

                validRows.Add(new AtpBatchRow(i, row, ParseSensorId(portStr), ParseChannelId(chStr), zoneStr, dist));
            }
            return validRows;
        }

        private async Task ExecuteBatchRowsAsync(List<AtpBatchRow> validRows)
        {
            var sensorIds = validRows.Select(r => r.SensorId).Distinct().ToList();
            var readings = await _sensorCommService.RequestTemperaturesAsync(sensorIds);
            var readingMap = readings.ToDictionary(r => r.SensorId, r => r.Temperature);

            foreach (var item in validRows)
            {
                if (!readingMap.TryGetValue(item.SensorId, out double mcTemp))
                    throw new InvalidOperationException($"No temperature reading returned for Port {item.SensorId}.");

                double? fibreTempOpt = await GetDtsFibreTemperatureAsync(item.ChannelId, item.ZoneStr, item.DistancePoint);
                ApplyRowComparisonResult(item.Row, mcTemp, fibreTempOpt);
            }
        }

        private async Task TogglePeriodicMonitoringAsync()
        {
            if (_isPeriodicRunning)
            {
                await StopPeriodicMonitoringAsync();
                return;
            }

            await StartPeriodicMonitoringAsync();
        }

        private async Task StartPeriodicMonitoringAsync()
        {
            if (!EnsureMcuConnectedForOperation("starting periodic monitoring"))
                return;

            var sensorIds = CollectConfiguredSensorIds();
            if (sensorIds.Count == 0)
            {
                MessageBox.Show("No configured test ports found.\n\nPlease enter a valid Distance Point (m) for at least one port before starting periodic monitoring.", "Information", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            bool started = await _sensorCommService.StartPeriodicAsync(sensorIds.Distinct());
            if (!started)
                return;

            _isPeriodicRunning = true;
            btnTogglePeriodic.Text = "Stop Periodic";
            btnTogglePeriodic.BackColor = Color.FromArgb(220, 53, 69);
            _sensorCommService.PeriodicDataReceived += SensorComm_PeriodicDataReceived;
        }

        private async Task StopPeriodicMonitoringAsync()
        {
            await _sensorCommService.StopPeriodicAsync();
            _sensorCommService.PeriodicDataReceived -= SensorComm_PeriodicDataReceived;
            _isPeriodicRunning = false;
            btnTogglePeriodic.Text = "Start Periodic";
            btnTogglePeriodic.BackColor = Color.FromArgb(40, 167, 69);
        }

        private List<byte> CollectConfiguredSensorIds()
        {
            var sensorIds = new List<byte>();
            for (int i = 0; i < dgvAtpTable.Rows.Count; i++)
            {
                var row = dgvAtpTable.Rows[i];
                if (row.IsNewRow) continue;

                string distStr = row.Cells["colDistance"].Value?.ToString()?.Trim() ?? "";
                if (double.TryParse(distStr, out double dist) && dist > 0)
                {
                    string portStr = row.Cells["colPort"].Value?.ToString() ?? "Port 1";
                    sensorIds.Add(ParseSensorId(portStr));
                }
            }
            return sensorIds;
        }

        private void SensorComm_PeriodicDataReceived(object? sender, List<SensorReading> readings)
        {
            if (this.IsDisposed || !this.IsHandleCreated) return;

            this.BeginInvoke(new Action(async () => await ApplyPeriodicReadingsAsync(readings)));
        }

        private async Task ApplyPeriodicReadingsAsync(List<SensorReading> readings)
        {
            if (dgvAtpTable.IsDisposed) return;

            var readingMap = readings.ToDictionary(r => r.SensorId, r => r.Temperature);
            for (int i = 0; i < dgvAtpTable.Rows.Count; i++)
            {
                var row = dgvAtpTable.Rows[i];
                if (!row.IsNewRow)
                    await UpdateRowFromPeriodicReadingAsync(row, readingMap);
            }
        }

        private async Task UpdateRowFromPeriodicReadingAsync(DataGridViewRow row, Dictionary<byte, double> readingMap)
        {
            string portStr = row.Cells["colPort"].Value?.ToString() ?? "Port 1";
            byte sensorId = ParseSensorId(portStr);
            if (!readingMap.TryGetValue(sensorId, out double mcTemp))
                return;

            string distStr = row.Cells["colDistance"].Value?.ToString()?.Trim() ?? "";
            double.TryParse(distStr, out double dist);

            string chStr = row.Cells["colChannelId"].Value?.ToString() ?? "";
            string zoneStr = row.Cells["colZoneId"].Value?.ToString() ?? "";

            double? fibreTempOpt = await GetDtsFibreTemperatureAsync(ParseChannelId(chStr), zoneStr, dist);
            ApplyRowComparisonResult(row, mcTemp, fibreTempOpt);
        }

        private void DgvAtpTable_CellValueChanged(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= dgvAtpTable.Rows.Count || e.ColumnIndex < 0)
                return;

            var row = dgvAtpTable.Rows[e.RowIndex];
            if (row.IsNewRow) return;

            string colName = dgvAtpTable.Columns[e.ColumnIndex].Name;
            switch (colName)
            {
                case "colChannelId":
                    HandleChannelCellChanged(row);
                    break;
                case "colZoneId":
                    HandleZoneCellChanged(row);
                    break;
                case "colDistance":
                    HandleDistanceCellChanged(row);
                    break;
                case "colMicroTemp":
                case "colFibreTemp":
                    HandleManualTemperatureCellChanged(row);
                    break;
            }
        }

        private void HandleChannelCellChanged(DataGridViewRow row)
        {
            if (row.Cells["colZoneId"] is not DataGridViewComboBoxCell zoneCell)
                return;

            string ch = row.Cells["colChannelId"].Value?.ToString() ?? "";
            var zones = GetZonesForChannel(ch);
            zoneCell.Items.Clear();
            foreach (var z in zones) zoneCell.Items.Add(z);

            if (zoneCell.Value == null || !zones.Contains(zoneCell.Value.ToString() ?? ""))
                zoneCell.Value = zones.Count > 0 ? zones[0] : "";

            string selectedZone = zoneCell.Value?.ToString() ?? "";
            ResetDistanceCellForZone(row, GetZoneInfo(ch, selectedZone));
            SetCellsDisabledState(row, true);
        }

        private void HandleZoneCellChanged(DataGridViewRow row)
        {
            string ch = row.Cells["colChannelId"].Value?.ToString() ?? "";
            string selectedZone = row.Cells["colZoneId"].Value?.ToString() ?? "";
            ResetDistanceCellForZone(row, GetZoneInfo(ch, selectedZone));
            SetCellsDisabledState(row, true);
        }

        private void ResetDistanceCellForZone(DataGridViewRow row, ZoneInfo? zoneInfo)
        {
            if (zoneInfo == null) return;

            row.Cells["colStart"].Value = zoneInfo.StartPoint.ToString("0.##");
            row.Cells["colEnd"].Value = zoneInfo.EndPoint.ToString("0.##");
            row.Cells["colDistance"].Value = "";
            row.Cells["colDistance"].ToolTipText = $"Enter point between {zoneInfo.StartPoint:0.##}m and {zoneInfo.EndPoint:0.##}m";
            row.Cells["colDistance"].Style.BackColor = Color.White;
            row.Cells["colDistance"].Style.ForeColor = dgvAtpTable.ForeColor;
        }

        private void HandleDistanceCellChanged(DataGridViewRow row)
        {
            string ch = row.Cells["colChannelId"].Value?.ToString() ?? "";
            string selectedZone = row.Cells["colZoneId"].Value?.ToString() ?? "";
            var zoneInfo = GetZoneInfo(ch, selectedZone);
            string distStr = row.Cells["colDistance"].Value?.ToString()?.Trim() ?? "";

            if (string.IsNullOrEmpty(distStr))
            {
                row.Cells["colDistance"].Style.BackColor = Color.White;
                row.Cells["colDistance"].Style.ForeColor = dgvAtpTable.ForeColor;
                if (zoneInfo != null)
                    row.Cells["colDistance"].ToolTipText = $"Enter point between {zoneInfo.StartPoint:0.##}m and {zoneInfo.EndPoint:0.##}m";
                return;
            }

            if (zoneInfo == null || !double.TryParse(distStr, out double dist))
                return;

            bool outOfRange = dist < zoneInfo.StartPoint || dist > zoneInfo.EndPoint;
            row.Cells["colDistance"].Style.BackColor = outOfRange ? Color.FromArgb(255, 235, 235) : Color.White;
            row.Cells["colDistance"].Style.ForeColor = outOfRange ? Color.DarkRed : dgvAtpTable.ForeColor;
            row.Cells["colDistance"].ToolTipText = outOfRange
                ? $"⚠ Point {dist}m is outside zone range ({zoneInfo.StartPoint:0.##}m – {zoneInfo.EndPoint:0.##}m)"
                : $"Valid point between {zoneInfo.StartPoint:0.##}m and {zoneInfo.EndPoint:0.##}m";
        }

        private void HandleManualTemperatureCellChanged(DataGridViewRow row)
        {
            string microVal = row.Cells["colMicroTemp"].Value?.ToString()?.Trim() ?? "";
            string fibreVal = row.Cells["colFibreTemp"].Value?.ToString()?.Trim() ?? "";

            if (double.TryParse(microVal, out double microTemp) &&
                double.TryParse(fibreVal, out double fibreTemp))
            {
                ApplyPassFailToRow(row, microTemp, fibreTemp);
            }
        }

        private void ClearTable()
        {
            if (dgvAtpTable.Rows.Count == 0 || (dgvAtpTable.Rows.Count == 1 && dgvAtpTable.Rows[0].IsNewRow)) return;

            var confirm = MessageBox.Show("Are you sure you want to reset all test rows?", "Confirm Reset", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm == DialogResult.Yes)
            {
                InitializeFixedPortRows();
            }
        }

        private void ExportToPdf()
        {
            if (dgvAtpTable.Rows.Count == 0 || (dgvAtpTable.Rows.Count == 1 && dgvAtpTable.Rows[0].IsNewRow))
            {
                MessageBox.Show("No records to export.", "Empty Table", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var sfd = new SaveFileDialog
            {
                Filter = "PDF Files (*.pdf)|*.pdf",
                FileName = $"ATP_Report_{DateTime.Now:yyyyMMdd_HHmmss}.pdf",
                Title = "Export ATP Records"
            };

            if (sfd.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                var doc = BuildAtpPdfDocument();
                var renderer = new MigraDoc.Rendering.PdfDocumentRenderer { Document = doc };
                renderer.RenderDocument();
                renderer.PdfDocument.Save(sfd.FileName);

                MessageBox.Show($"Report exported successfully to:\n{sfd.FileName}", "Export Successful", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to export report:\n\n{ex.Message}", "Export Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private MigraDoc.DocumentObjectModel.Document BuildAtpPdfDocument()
        {
            var doc = new MigraDoc.DocumentObjectModel.Document();
            doc.Info.Title = "ATP Report";
            doc.Styles["Normal"]!.Font.Name = "Arial";
            doc.Styles["Normal"]!.Font.Size = 8;

            var section = ConfigureAtpPdfSection(doc);
            var title = section.AddParagraph("ATP – Acceptance Test Procedure Report");
            title.Format.Font.Size = 14;
            title.Format.Font.Bold = true;
            title.Format.SpaceAfter = MigraDoc.DocumentObjectModel.Unit.FromPoint(8);

            var columns = GetAtpPdfColumns();
            var table = CreateAtpPdfTable(section, columns);
            PopulateAtpPdfRows(table, columns);
            return doc;
        }

        private static MigraDoc.DocumentObjectModel.Section ConfigureAtpPdfSection(MigraDoc.DocumentObjectModel.Document doc)
        {
            var section = doc.AddSection();
            section.PageSetup = doc.DefaultPageSetup.Clone();
            section.PageSetup.PageFormat = MigraDoc.DocumentObjectModel.PageFormat.A4;
            section.PageSetup.Orientation = MigraDoc.DocumentObjectModel.Orientation.Landscape;
            section.PageSetup.LeftMargin = MigraDoc.DocumentObjectModel.Unit.FromCentimeter(1.2);
            section.PageSetup.RightMargin = MigraDoc.DocumentObjectModel.Unit.FromCentimeter(1.2);
            section.PageSetup.TopMargin = MigraDoc.DocumentObjectModel.Unit.FromCentimeter(1.5);
            section.PageSetup.BottomMargin = MigraDoc.DocumentObjectModel.Unit.FromCentimeter(3.5);
            section.PageSetup.FooterDistance = MigraDoc.DocumentObjectModel.Unit.FromCentimeter(0.8);

            // Bottom-left sign-off labels: values are filled in by hand after printing
            foreach (var label in new[] { "Date:", "Tested by:", "Approved by:" })
            {
                var signLine = section.Footers.Primary.AddParagraph(label);
                signLine.Format.Alignment = MigraDoc.DocumentObjectModel.ParagraphAlignment.Left;
                signLine.Format.Font.Size = 10;
                signLine.Format.Font.Bold = true;
                signLine.Format.SpaceAfter = MigraDoc.DocumentObjectModel.Unit.FromPoint(10);
            }

            return section;
        }

        private static List<(string Header, string? ColName, double WidthCm)> GetAtpPdfColumns()
        {
            // Same columns as the on-screen table (without the Action button)
            return new List<(string Header, string? ColName, double WidthCm)>
            {
                ("#", null, 1.0),
                ("Port", "colPort", 2.2),
                ("Channel", "colChannelId", 3.0),
                ("Zone", "colZoneId", 3.0),
                ("Start (m)", "colStart", 2.2),
                ("End (m)", "colEnd", 2.2),
                ("Distance Point (m)", "colDistance", 2.8),
                ("MC Temp (°C)", "colMicroTemp", 2.6),
                ("Fibre Temp (°C)", "colFibreTemp", 2.6),
                ("Diff (°C)", "colDifference", 2.2),
                ("Status", "colPassFail", 3.2)
            };
        }

        private static MigraDoc.DocumentObjectModel.Tables.Table CreateAtpPdfTable(
            MigraDoc.DocumentObjectModel.Section section,
            List<(string Header, string? ColName, double WidthCm)> columns)
        {
            var table = section.AddTable();
            table.Borders.Width = 0.5;
            table.Borders.Color = MigraDoc.DocumentObjectModel.Colors.Gray;
            table.Format.Alignment = MigraDoc.DocumentObjectModel.ParagraphAlignment.Center;

            foreach (var c in columns)
            {
                table.AddColumn(MigraDoc.DocumentObjectModel.Unit.FromCentimeter(c.WidthCm));
            }

            var header = table.AddRow();
            header.HeadingFormat = true; // repeat header on every page
            header.Format.Font.Bold = true;
            header.Shading.Color = new MigraDoc.DocumentObjectModel.Color(241, 243, 245);
            header.VerticalAlignment = MigraDoc.DocumentObjectModel.Tables.VerticalAlignment.Center;
            header.Height = MigraDoc.DocumentObjectModel.Unit.FromCentimeter(0.9);
            header.HeightRule = MigraDoc.DocumentObjectModel.Tables.RowHeightRule.AtLeast;
            for (int i = 0; i < columns.Count; i++)
            {
                header.Cells[i].AddParagraph(columns[i].Header);
            }

            return table;
        }

        private void PopulateAtpPdfRows(
            MigraDoc.DocumentObjectModel.Tables.Table table,
            List<(string Header, string? ColName, double WidthCm)> columns)
        {
            int rNum = 1;
            foreach (DataGridViewRow gridRow in dgvAtpTable.Rows)
            {
                if (gridRow.IsNewRow) continue;

                var pdfRow = table.AddRow();
                pdfRow.VerticalAlignment = MigraDoc.DocumentObjectModel.Tables.VerticalAlignment.Center;
                pdfRow.Height = MigraDoc.DocumentObjectModel.Unit.FromCentimeter(0.8); // roomy rows
                pdfRow.HeightRule = MigraDoc.DocumentObjectModel.Tables.RowHeightRule.AtLeast;

                for (int i = 0; i < columns.Count; i++)
                {
                    string text = columns[i].Header == "#"
                        ? rNum.ToString()
                        : gridRow.Cells[columns[i].ColName!].Value?.ToString() ?? "";

                    var para = pdfRow.Cells[i].AddParagraph(text);
                    if (columns[i].ColName == "colPassFail")
                        ApplyPdfStatusStyle(para, text);
                }
                rNum++;
            }
        }

        private static void ApplyPdfStatusStyle(MigraDoc.DocumentObjectModel.Paragraph para, string text)
        {
            para.Format.Font.Bold = true;
            if (text == "PASS")
                para.Format.Font.Color = new MigraDoc.DocumentObjectModel.Color(40, 167, 69);
            else if (text == "FAIL" || text == "ERROR")
                para.Format.Font.Color = new MigraDoc.DocumentObjectModel.Color(220, 53, 69);
            else if (text == "NO FIBRE DATA")
                para.Format.Font.Color = new MigraDoc.DocumentObjectModel.Color(255, 140, 0);
        }
    }
}
