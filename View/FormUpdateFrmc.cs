using System;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FRCM.View
{
    /// <summary>
    /// Dialog that lets Manufacturer select an encrypted FRMC update package (.zip)
    /// from any drive (CD, USB pendrive, or local folder), upload it over the
    /// authenticated Control WebSocket, and monitor UpdateAgent progress until completion.
    /// </summary>
    public class FormUpdateFrmc : Form
    {
        private const int ChunkSizeBytes = 128 * 1024; // 128 KB raw chunks (~174 KB base64)

        private static readonly string LastPackageStateFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FRCM",
            "last_update_package.txt");

        private readonly CustomWebSocketClient _wsClient;
        private readonly Action<bool> _setOtaRestartExpected;

        private readonly TextBox txtPackagePath;
        private readonly CheckBox chkForceUpdate;
        private readonly Label lblBoardInfo;
        private readonly Label lblPackageInfo;
        private readonly ProgressBar progressBar;
        private readonly RichTextBox txtStatusLog;
        private readonly Button btnBrowse;
        private readonly Button btnStartUpdate;
        private readonly Button btnClose;

        private string? _currentFrmcVersion;
        private string _expectedDeviceId = "ABCD123";
        private bool _isUpdating = false;
        private CancellationTokenSource? _updateCts;

        public string? PackageFileName { get; private set; }
        public string? UpdatedVersion { get; private set; }

        public FormUpdateFrmc(CustomWebSocketClient wsClient, Action<bool> setOtaRestartExpected)
        {
            _wsClient = wsClient ?? throw new ArgumentNullException(nameof(wsClient));
            _setOtaRestartExpected = setOtaRestartExpected ?? (_ => { });

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            float scale = DeviceDpi / 96f;

            Text = "Update FRMC (Encrypted Package)";
            Size = new Size((int)(680 * scale), (int)(465 * scale));
            MinimumSize = new Size((int)(600 * scale), (int)(405 * scale));
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 8,
                Padding = new Padding((int)(14 * scale))
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            lblBoardInfo = new Label
            {
                Text = "Board Device ID: Checking...  |  Current FRMC Version: Checking...",
                AutoSize = true,
                Font = new Font(Font, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 64, 120),
                Margin = new Padding(0, 0, 0, 8)
            };
            layout.SetColumnSpan(lblBoardInfo, 3);

            var lblPackage = new Label
            {
                Text = "Update Package (.zip):",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 6, 8, 6)
            };

            txtPackagePath = new TextBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 8, 4),
                Text = LoadSavedPackagePath()
            };
            txtPackagePath.TextChanged += (_, _) => UpdatePackagePreview();

            btnBrowse = new Button
            {
                Text = "Browse...",
                AutoSize = true,
                Margin = new Padding(0, 3, 0, 3)
            };
            btnBrowse.Click += BtnBrowse_Click;

            chkForceUpdate = new CheckBox
            {
                Name = "chkForceUpdate",
                Text = "Force Update (allow same or older version without '_f' filename)",
                AutoSize = true,
                Checked = false,
                Margin = new Padding(0, 2, 0, 4)
            };
            chkForceUpdate.CheckedChanged += (_, _) => UpdatePackagePreview();
            layout.SetColumnSpan(chkForceUpdate, 3);

            lblPackageInfo = new Label
            {
                Text = "Select an encrypted FRMC update package (*.zip) from a CD, pendrive, or folder.",
                AutoSize = false,
                Height = (int)(34 * scale),
                Dock = DockStyle.Fill,
                ForeColor = Color.DimGray,
                Margin = new Padding(0, 4, 0, 6)
            };
            layout.SetColumnSpan(lblPackageInfo, 3);

            var lblHint = new Label
            {
                Text = "Only the signed & encrypted .zip package is sent over the existing Ethernet connection — no private keys or plaintext binaries are required.",
                AutoSize = false,
                Height = (int)(32 * scale),
                Dock = DockStyle.Fill,
                ForeColor = Color.FromArgb(64, 64, 64),
                Margin = new Padding(0, 0, 0, 6)
            };
            layout.SetColumnSpan(lblHint, 3);

            progressBar = new ProgressBar
            {
                Dock = DockStyle.Fill,
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Height = (int)(22 * scale),
                Margin = new Padding(0, 2, 0, 8)
            };
            layout.SetColumnSpan(progressBar, 3);

            txtStatusLog = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = Color.FromArgb(245, 246, 248),
                Font = new Font("Consolas", 9F),
                Margin = new Padding(0, 0, 0, 8)
            };
            layout.SetColumnSpan(txtStatusLog, 3);

            var buttonPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true
            };
            layout.SetColumnSpan(buttonPanel, 3);

            btnClose = new Button
            {
                Text = "Close",
                AutoSize = true,
                DialogResult = DialogResult.Cancel,
                Margin = new Padding(6, 0, 0, 0)
            };

            btnStartUpdate = new Button
            {
                Text = "Update FRMC",
                AutoSize = true
            };
            btnStartUpdate.Click += BtnStartUpdate_Click;

            buttonPanel.Controls.Add(btnClose);
            buttonPanel.Controls.Add(btnStartUpdate);

            layout.Controls.Add(lblBoardInfo, 0, 0);
            layout.Controls.Add(lblPackage, 0, 1);
            layout.Controls.Add(txtPackagePath, 1, 1);
            layout.Controls.Add(btnBrowse, 2, 1);
            layout.Controls.Add(chkForceUpdate, 0, 2);
            layout.Controls.Add(lblPackageInfo, 0, 3);
            layout.Controls.Add(lblHint, 0, 4);
            layout.Controls.Add(progressBar, 0, 5);
            layout.Controls.Add(txtStatusLog, 0, 6);
            layout.Controls.Add(buttonPanel, 0, 7);

            Controls.Add(layout);
            AcceptButton = btnStartUpdate;
            CancelButton = btnClose;

            Shown += async (_, _) => await RefreshBoardUpdateInfoAsync();
            FormClosing += FormUpdateFrmc_FormClosing;
            UpdatePackagePreview();
        }

        private async Task RefreshBoardUpdateInfoAsync()
        {
            try
            {
                var status = await _wsClient.GetFrmcUpdateStatusAsync();
                if (status != null && status.Success)
                {
                    if (!string.IsNullOrWhiteSpace(status.ExpectedDeviceId))
                        _expectedDeviceId = status.ExpectedDeviceId.Trim();
                    if (!string.IsNullOrWhiteSpace(status.CurrentFrmcVersion))
                        _currentFrmcVersion = status.CurrentFrmcVersion.Trim();
                }

                if (string.IsNullOrWhiteSpace(_currentFrmcVersion) ||
                    string.Equals(_currentFrmcVersion, "Unknown", StringComparison.OrdinalIgnoreCase))
                {
                    string? ver = await _wsClient.GetFrmcVersionAsync();
                    if (!string.IsNullOrWhiteSpace(ver))
                        _currentFrmcVersion = ver.Trim();
                }

                lblBoardInfo.Text = $"Board Device ID: {_expectedDeviceId}  |  Current FRMC Version: {_currentFrmcVersion ?? "Unknown"}";
                lblBoardInfo.ForeColor = Color.FromArgb(30, 64, 120);
            }
            catch
            {
                lblBoardInfo.Text = $"Board Device ID: {_expectedDeviceId}  |  Current FRMC Version: Unavailable";
                lblBoardInfo.ForeColor = Color.DarkOrange;
            }
            UpdatePackagePreview();
        }

        private void FormUpdateFrmc_FormClosing(object? sender, FormClosingEventArgs e)
        {
            if (_isUpdating)
            {
                e.Cancel = true;
                return;
            }
            _updateCts?.Cancel();
            _setOtaRestartExpected(false);
        }

        private void BtnBrowse_Click(object? sender, EventArgs e)
        {
            using var dialog = new OpenFileDialog
            {
                Title = "Select Encrypted FRMC Update Package",
                Filter = "FRMC Update Packages (*.zip)|*.zip|All Files (*.*)|*.*",
                CheckFileExists = true,
                InitialDirectory = ResolveInitialBrowseDirectory(txtPackagePath.Text)
            };

            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                txtPackagePath.Text = dialog.FileName;
            }
        }

        private void UpdatePackagePreview()
        {
            string zipPath = txtPackagePath.Text.Trim();
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            {
                lblPackageInfo.ForeColor = Color.DimGray;
                lblPackageInfo.Text = "Select an encrypted FRMC update package (*.zip) from a CD, pendrive, or folder.";
                return;
            }

            if (ValidateEncryptedZipPackage(zipPath, out string pkgVersion, out _, out long sizeBytes, out string error))
            {
                double sizeMb = sizeBytes / (1024.0 * 1024.0);
                string fileName = Path.GetFileName(zipPath);

                if (!TryResolveUploadPackageMode(fileName, _expectedDeviceId, chkForceUpdate.Checked,
                        out bool isFileForce, out bool isForce, out _))
                {
                    lblPackageInfo.ForeColor = Color.Firebrick;
                    lblPackageInfo.Text = $"Device ID mismatch | Expected '{_expectedDeviceId}.zip' or '{_expectedDeviceId}_f.zip' (found '{fileName}')";
                    return;
                }

                if (isForce)
                {
                    lblPackageInfo.ForeColor = Color.DarkGreen;
                    string sourceTag = isFileForce ? "_f.zip" : "checkbox enabled";
                    lblPackageInfo.Text = $"Ready | Force Update ({sourceTag}) | Package: {pkgVersion} (Current: {_currentFrmcVersion ?? "Unknown"}) | Size: {sizeMb:F2} MB";
                }
                else
                {
                    int? cmp = CompareVersions(_currentFrmcVersion, pkgVersion);
                    if (cmp.HasValue && cmp.Value <= 0)
                    {
                        lblPackageInfo.ForeColor = Color.Firebrick;
                        lblPackageInfo.Text = $"Blocked | Standard update needs version > {_currentFrmcVersion} (Package: {pkgVersion}). Check 'Force Update' or use '{_expectedDeviceId}_f.zip'.";
                    }
                    else if (cmp.HasValue && cmp.Value > 0)
                    {
                        lblPackageInfo.ForeColor = Color.DarkGreen;
                        lblPackageInfo.Text = $"Ready | Standard Update ({_currentFrmcVersion} -> {pkgVersion}) | Size: {sizeMb:F2} MB";
                    }
                    else
                    {
                        lblPackageInfo.ForeColor = Color.DarkGreen;
                        lblPackageInfo.Text = $"Valid encrypted package | Standard ({fileName}) | Version: {pkgVersion} | Size: {sizeMb:F2} MB";
                    }
                }
            }
            else
            {
                lblPackageInfo.ForeColor = Color.Firebrick;
                lblPackageInfo.Text = $"Invalid package: {error}";
            }
        }

        private async void BtnStartUpdate_Click(object? sender, EventArgs e)
        {
            if (_isUpdating)
                return;

            string zipPath = txtPackagePath.Text.Trim();
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            {
                MessageBox.Show("Please select a valid FRMC update .zip package.", "Validation Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!ValidateEncryptedZipPackage(zipPath, out string pkgVersion, out _, out long fileSize, out string validationError))
            {
                MessageBox.Show(
                    $"The selected package failed pre-flight validation:\n\n{validationError}",
                    "Invalid Update Package",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return;
            }

            if (!_wsClient.IsConnected)
            {
                MessageBox.Show("Not connected to FRMC server. Please wait for connection before updating.",
                    "Not Connected", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string fileName = Path.GetFileName(zipPath);

            // Refresh live Device ID & Version from Pi before pre-flight validation
            await RefreshBoardUpdateInfoAsync();

            if (!TryResolveUploadPackageMode(fileName, _expectedDeviceId, chkForceUpdate.Checked,
                    out bool isFileForce, out bool isForce, out string uploadFileName))
            {
                MessageBox.Show(
                    $"Device ID mismatch.\n\n" +
                    $"Selected file: {fileName}\n" +
                    $"Expected filename: {_expectedDeviceId}.zip (Standard) or {_expectedDeviceId}_f.zip (Force)",
                    "Device ID Mismatch",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return;
            }

            if (!isForce)
            {
                int? cmp = CompareVersions(_currentFrmcVersion, pkgVersion);
                if (cmp.HasValue && cmp.Value <= 0)
                {
                    MessageBox.Show(
                        $"Standard update rejected.\n\n" +
                        $"Current FRMC Version: {_currentFrmcVersion}\n" +
                        $"Selected Package Version: {pkgVersion}\n\n" +
                        $"Standard '{_expectedDeviceId}.zip' requires a strictly newer version.\n" +
                        $"Check 'Force Update' or use '{_expectedDeviceId}_f.zip' if you want to Force update this version.",
                        "Version Check Failed",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    return;
                }
            }

            string modeDesc = isFileForce
                ? "Force Update (_f.zip — version check skipped)"
                : isForce
                    ? "Force Update (checkbox enabled — version check skipped)"
                    : "Standard Update (version check passed)";

            var confirm = MessageBox.Show(
                $"Deploy encrypted package to Raspberry Pi?\n\n" +
                $"Device ID: {_expectedDeviceId}\n" +
                $"Package: {fileName}\n" +
                $"Mode: {modeDesc}\n" +
                $"Current Version: {_currentFrmcVersion ?? "Unknown"}  ->  Package Version: {pkgVersion}\n\n" +
                "UpdateAgent will verify the RSA signature before restarting FRMC. Continue?",
                "Confirm FRMC Update",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);

            if (confirm != DialogResult.Yes)
                return;

            SetBusyState(true);
            txtStatusLog.Clear();
            progressBar.Value = 0;

            _updateCts?.Dispose();
            _updateCts = new CancellationTokenSource();
            var ct = _updateCts.Token;

            try
            {
                SaveLastPackagePath(zipPath);
                AppendLog($"Selected package: {zipPath} (v{pkgVersion}, {fileSize:N0} bytes)");
                if (!string.Equals(uploadFileName, fileName, StringComparison.OrdinalIgnoreCase))
                {
                    AppendLog($"Force Update enabled: staging '{fileName}' as '{uploadFileName}' to skip board version check.");
                }

                // 1. Compute SHA-256 checksum locally
                AppendLog("Computing SHA-256 checksum...");
                string sha256 = await Task.Run(() => ComputeSha256Hex(zipPath), ct);
                progressBar.Value = 3;

                // 2. Start OTA upload session on FRMC
                AppendLog("Initiating authenticated upload over Control WebSocket...");
                var beginResult = await _wsClient.BeginFrmcUpdateUploadAsync(uploadFileName, fileSize, sha256);
                if (!beginResult.Success || string.IsNullOrEmpty(beginResult.UploadId))
                {
                    FailUpdate($"Upload rejected by FRMC: {beginResult.Error ?? "Unknown error"}");
                    return;
                }

                string uploadId = beginResult.UploadId;
                progressBar.Value = 5;

                // 3. Stream .zip in 128 KB chunks sequentially
                byte[] buffer = new byte[ChunkSizeBytes];
                long sentBytes = 0;
                int chunkIndex = 0;

                await using (var fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    int bytesRead;
                    while ((bytesRead = await fs.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
                    {
                        var chunkResult = await _wsClient.UploadFrmcUpdateChunkAsync(uploadId, chunkIndex, buffer, bytesRead);
                        if (!chunkResult.Success)
                        {
                            FailUpdate($"Upload failed at chunk {chunkIndex}: {chunkResult.Error ?? "Unknown error"}");
                            return;
                        }

                        sentBytes += bytesRead;
                        chunkIndex++;
                        int uploadPercent = 5 + (int)Math.Min(55, (sentBytes * 55L) / Math.Max(1L, fileSize));
                        progressBar.Value = uploadPercent;
                    }
                }

                AppendLog($"Uploaded {chunkIndex} chunks ({sentBytes:N0} bytes). Verifying checksum on board...");

                // 4. Enable silent auto-reconnect BEFORE handing off to UpdateAgent
                _setOtaRestartExpected(true);

                var completeResult = await _wsClient.CompleteFrmcUpdateUploadAsync(uploadId);
                if (!completeResult.Success || string.IsNullOrEmpty(completeResult.RequestId))
                {
                    _setOtaRestartExpected(false);
                    FailUpdate($"Package finalization failed: {completeResult.Message ?? "Unknown error"}");
                    return;
                }

                string requestId = completeResult.RequestId;
                progressBar.Value = 62;
                AppendLog($"Package queued for UpdateAgent (Request ID: {requestId}). Monitoring installation...");

                // 5. Poll UpdateAgent status (handling brief frmc.service restart cleanly)
                await MonitorUpdateProgressAsync(requestId, fileName, ct);
            }
            catch (OperationCanceledException)
            {
                AppendLog("Update monitoring cancelled.");
            }
            catch (Exception ex)
            {
                FailUpdate($"Unexpected error during update: {ex.Message}");
            }
            finally
            {
                _setOtaRestartExpected(false);
                SetBusyState(false);
            }
        }

        private async Task MonitorUpdateProgressAsync(string requestId, string fileName, CancellationToken ct)
        {
            string lastMessageLogged = string.Empty;
            bool disconnectLogged = false;
            var deadline = DateTime.UtcNow.AddSeconds(150);

            while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
            {
                await Task.Delay(1500, ct);

                if (!_wsClient.IsConnected)
                {
                    if (!disconnectLogged)
                    {
                        AppendLog("FRMC service restarting to apply update — waiting for automatic reconnect...");
                        disconnectLogged = true;
                        progressBar.Value = Math.Max(progressBar.Value, 85);
                    }
                    continue;
                }

                if (disconnectLogged)
                {
                    AppendLog("Reconnected to FRMC. Reading final verification status...");
                    disconnectLogged = false;
                }

                var status = await _wsClient.GetFrmcUpdateStatusAsync();
                if (status == null || !status.Success)
                    continue;

                if (!string.Equals(status.RequestId, requestId, StringComparison.Ordinal))
                    continue;

                string statusLine = string.IsNullOrWhiteSpace(status.Message) ? status.State : status.Message;
                if (!string.Equals(statusLine, lastMessageLogged, StringComparison.Ordinal))
                {
                    AppendLog($"[{status.State}] {statusLine}");
                    lastMessageLogged = statusLine;
                }

                if (status.Progress > 0)
                {
                    int uiPercent = Math.Min(100, 60 + (status.Progress * 40) / 100);
                    progressBar.Value = Math.Max(progressBar.Value, uiPercent);
                }

                if (string.Equals(status.State, "Completed", StringComparison.OrdinalIgnoreCase) || status.UpdateSuccess == true)
                {
                    progressBar.Value = 100;
                    string confirmedVersion = !string.IsNullOrWhiteSpace(status.Version)
                        ? status.Version
                        : status.CurrentFrmcVersion;

                    PackageFileName = fileName;
                    UpdatedVersion = confirmedVersion;
                    AppendLog($"UPDATE COMPLETE — Running FRMC Version: {confirmedVersion}");

                    MessageBox.Show(
                        $"FRMC updated successfully!\n\nRunning Version: {confirmedVersion}",
                        "Update Successful",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);

                    DialogResult = DialogResult.OK;
                    _isUpdating = false;
                    Close();
                    return;
                }

                if (string.Equals(status.State, "Failed", StringComparison.OrdinalIgnoreCase) || status.UpdateSuccess == false)
                {
                    FailUpdate(string.IsNullOrWhiteSpace(status.Message) ? "UpdateAgent reported failure." : status.Message);
                    return;
                }
            }

            FailUpdate("Timed out waiting for UpdateAgent confirmation. Check FRMC Current Version to verify board status.");
        }

        private void FailUpdate(string errorMessage)
        {
            AppendLog($"ERROR: {errorMessage}");
            MessageBox.Show(errorMessage, "FRMC Update Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private void SetBusyState(bool busy)
        {
            _isUpdating = busy;
            btnBrowse.Enabled = !busy;
            btnStartUpdate.Enabled = !busy;
            btnClose.Enabled = !busy;
            chkForceUpdate.Enabled = !busy;
            txtPackagePath.ReadOnly = busy;
            ControlBox = !busy;
        }

        private void AppendLog(string message)
        {
            if (InvokeRequired)
            {
                BeginInvoke(() => AppendLog(message));
                return;
            }

            txtStatusLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
            txtStatusLog.ScrollToCaret();
        }

        private static bool ValidateEncryptedZipPackage(
            string zipPath,
            out string version,
            out bool isForce,
            out long fileSize,
            out string error)
        {
            version = "Unknown";
            isForce = Path.GetFileName(zipPath).EndsWith("_f.zip", StringComparison.OrdinalIgnoreCase);
            fileSize = 0;
            error = string.Empty;

            try
            {
                var fi = new FileInfo(zipPath);
                fileSize = fi.Length;
                if (fileSize <= 0)
                {
                    error = "ZIP file is empty.";
                    return false;
                }

                using var archive = ZipFile.OpenRead(zipPath);
                bool hasPkg = false;
                bool hasSig = false;
                ZipArchiveEntry? configEntry = null;

                foreach (var entry in archive.Entries)
                {
                    string name = entry.Name;
                    if (string.Equals(name, "FireRakshak.FRMC.Host", StringComparison.OrdinalIgnoreCase) ||
                        name.EndsWith(".pem", StringComparison.OrdinalIgnoreCase))
                    {
                        error = $"Unencrypted binary or key file found inside ZIP ('{entry.FullName}').";
                        return false;
                    }

                    if (name.EndsWith(".pkg", StringComparison.OrdinalIgnoreCase))
                        hasPkg = true;
                    else if (name.EndsWith(".sig", StringComparison.OrdinalIgnoreCase))
                        hasSig = true;
                    else if (string.Equals(entry.FullName.Replace('\\', '/'), "config.json", StringComparison.OrdinalIgnoreCase))
                        configEntry = entry;
                }

                if (!hasPkg || !hasSig || configEntry == null)
                {
                    error = "ZIP must contain encrypted .pkg, RSA .sig, and config.json (created by package_usb_update.ps1).";
                    return false;
                }

                using var stream = configEntry.Open();
                using var doc = JsonDocument.Parse(stream);
                if (doc.RootElement.TryGetProperty("SoftwareVersion", out var verProp))
                {
                    version = verProp.GetString() ?? "Unknown";
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static bool TryResolveUploadPackageMode(
            string fileName,
            string expectedDeviceId,
            bool forceCheckboxChecked,
            out bool isFileForce,
            out bool isEffectiveForce,
            out string uploadFileName)
        {
            if (!IsMatchingDeviceIdPackage(fileName, expectedDeviceId, out isFileForce))
            {
                isEffectiveForce = false;
                uploadFileName = string.Empty;
                return false;
            }

            isEffectiveForce = isFileForce || forceCheckboxChecked;
            uploadFileName = (!isFileForce && forceCheckboxChecked)
                ? $"{expectedDeviceId}_f.zip"
                : fileName;
            return true;
        }

        private static bool IsMatchingDeviceIdPackage(string fileName, string expectedDeviceId, out bool isForce)
        {
            string regularName = $"{expectedDeviceId}.zip";
            string forceName = $"{expectedDeviceId}_f.zip";

            if (string.Equals(fileName, forceName, StringComparison.OrdinalIgnoreCase))
            {
                isForce = true;
                return true;
            }

            if (string.Equals(fileName, regularName, StringComparison.OrdinalIgnoreCase))
            {
                isForce = false;
                return true;
            }

            isForce = false;
            return false;
        }

        private static int? CompareVersions(string? currentVersion, string? packageVersion)
        {
            if (Version.TryParse(currentVersion?.Trim(), out var current) &&
                Version.TryParse(packageVersion?.Trim(), out var package))
            {
                return package.CompareTo(current);
            }
            return null;
        }

        private static string ComputeSha256Hex(string filePath)
        {
            using var fs = File.OpenRead(filePath);
            using var sha = SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(fs));
        }

        private static string ResolveInitialBrowseDirectory(string currentText)
        {
            if (!string.IsNullOrWhiteSpace(currentText))
            {
                string? dir = File.Exists(currentText) ? Path.GetDirectoryName(currentText) : currentText;
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    return dir;
            }

            string downloads = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads");
            if (Directory.Exists(downloads))
                return downloads;

            return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }

        private static string LoadSavedPackagePath()
        {
            try
            {
                if (File.Exists(LastPackageStateFile))
                {
                    string saved = File.ReadAllText(LastPackageStateFile).Trim();
                    if (File.Exists(saved))
                        return saved;
                }
            }
            catch { }
            return string.Empty;
        }

        private static void SaveLastPackagePath(string packagePath)
        {
            try
            {
                string? dir = Path.GetDirectoryName(LastPackageStateFile);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllText(LastPackageStateFile, packagePath);
            }
            catch { }
        }
    }
}
