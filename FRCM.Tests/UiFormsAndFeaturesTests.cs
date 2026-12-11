using System.Windows.Forms;
using FluentAssertions;
using FRCM.Services;
using FRCM.View;
using Moq;
using Xunit;

namespace FRCM.Tests;

public class UiFormsAndFeaturesTests
{
    private static IEnumerable<Control> GetAllControls(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (Control nested in GetAllControls(child))
                yield return nested;
        }
    }

    [Fact]
    public void ServerIpEntryForm_InitializesWithValidDefaultsAndBounds()
    {
        using var form = new ServerIpEntryForm();

        form.Text.Should().Be("Fire Rakshak - Server Connection");
        var txtIp = GetAllControls(form).OfType<TextBox>().Single();
        txtIp.MaxLength.Should().Be(15);
        GetAllControls(form).OfType<Button>().Select(b => b.Text)
            .Should().Contain(new[] { "Connect", "Exit" });
    }

    [Fact]
    public void LoginPopup_DisablesCredentialsUntilRoleIsSelected()
    {
        using var popup = new LoginPopup();

        popup.Text.Should().Be("Fire Rakshak - Login");
        var cmbRole = GetAllControls(popup).OfType<ComboBox>().Single();
        var textBoxes = GetAllControls(popup).OfType<TextBox>().ToList();

        cmbRole.Items.Cast<object>().Should().Equal("Manufacturer", "Admin", "User");
        textBoxes.Should().HaveCount(2);
        textBoxes.All(tb => !tb.Enabled).Should().BeTrue();

        cmbRole.SelectedItem = "Admin";
        popup.Role.Should().Be("Admin");
        textBoxes.All(tb => tb.Enabled).Should().BeTrue();
    }

    [Fact]
    public void LoadingForm_UpdatesStatusAndProgressBarSafely()
    {
        using var form = new LoadingForm();

        form.UpdateStatus("Loading DTS Configuration...");
        form.SetProgress(60);

        var pb = GetAllControls(form).OfType<ProgressBar>().Single();
        var labels = GetAllControls(form).OfType<Label>().Select(l => l.Text);

        pb.Style.Should().Be(ProgressBarStyle.Blocks);
        pb.Value.Should().Be(60);
        labels.Should().Contain("Loading DTS Configuration...");
    }

    [Fact]
    public void ConnectingPopup_ConfiguresTopMostWarningAndStatusUpdate()
    {
        using var popup = new ConnectingPopup();

        popup.Text.Should().Be("FRMC Connection Lost");
        popup.TopMost.Should().BeTrue();
        popup.ControlBox.Should().BeFalse();

        popup.UpdateStatus("Pinging 192.168.1.50...");
        GetAllControls(popup).OfType<Label>().Select(l => l.Text)
            .Should().Contain("Pinging 192.168.1.50...");
        GetAllControls(popup).OfType<Button>().Select(b => b.Text)
            .Should().Contain(new[] { "Retry", "Close" });
    }

    [Fact]
    public void AboutForm_DisplaysFireRakshakVersionAndBranding()
    {
        using var form = new AboutForm();

        form.Text.Should().Be("About");
        var labelTexts = GetAllControls(form).OfType<Label>().Select(l => l.Text).ToList();
        labelTexts.Should().Contain("Fire Rakshak");
        labelTexts.Should().Contain("Version 1.0");
    }

    [Fact]
    public void FormUpdateFrmc_InitializesEncryptedPackageUploadControls()
    {
        using var ws = new CustomWebSocketClient();
        using var form = new FormUpdateFrmc(ws, _ => { });

        form.Text.Should().Be("Update FRMC (Encrypted Package)");
        GetAllControls(form).OfType<Button>().Select(b => b.Text)
            .Should().Contain(new[] { "Browse...", "Update FRMC", "Close" });
        GetAllControls(form).OfType<CheckBox>().Should().ContainSingle(c =>
            c.Name == "chkForceUpdate" && !c.Checked && c.Enabled);
        GetAllControls(form).OfType<ProgressBar>().Should().ContainSingle();
        GetAllControls(form).OfType<RichTextBox>().Should().ContainSingle(r => r.ReadOnly);
    }

    [Theory]
    [InlineData("ABCD123.zip", "ABCD123", false, true, false, false, "ABCD123.zip")]
    [InlineData("ABCD123.zip", "ABCD123", true, true, false, true, "ABCD123_f.zip")]
    [InlineData("ABCD123_f.zip", "ABCD123", false, true, true, true, "ABCD123_f.zip")]
    [InlineData("ABCD123_f.zip", "ABCD123", true, true, true, true, "ABCD123_f.zip")]
    [InlineData("OTHER999.zip", "ABCD123", true, false, false, false, "")]
    public void FormUpdateFrmc_TryResolveUploadPackageMode_HandlesForceCheckboxAndFileSuffix(
        string fileName,
        string deviceId,
        bool forceChecked,
        bool expectedMatch,
        bool expectedFileForce,
        bool expectedEffectiveForce,
        string expectedUploadFileName)
    {
        bool matched = FormUpdateFrmc.TryResolveUploadPackageMode(
            fileName,
            deviceId,
            forceChecked,
            out bool isFileForce,
            out bool isEffectiveForce,
            out string uploadFileName);

        matched.Should().Be(expectedMatch);
        isFileForce.Should().Be(expectedFileForce);
        isEffectiveForce.Should().Be(expectedEffectiveForce);
        uploadFileName.Should().Be(expectedUploadFileName);
    }

    [Fact]
    public void FormDtsNetworkConfiguration_InitializesDefaultMacAndNetworkFields()
    {
        using var ws = new CustomWebSocketClient();
        using var form = new FormDtsNetworkConfiguration(ws, "Manufacturer");

        form.Text.Should().Be("IP configuration of DTS");
        var texts = GetAllControls(form).OfType<TextBox>().Select(t => t.Text).ToList();
        texts.Should().Contain("192.168.24.11");
        texts.Should().Contain("255.255.255.0");
        texts.Should().Contain("B4 - C0 - A8 - 18 - 01 - C2");
    }

    [Fact]
    public void FormLightConfiguration_AllowsEditingOnlyPumpCurrentAndLocksOthers()
    {
        using var ws = new CustomWebSocketClient();
        using var form = new FormLightConfiguration(ws, "Manufacturer");

        form.Text.Should().Be("Laser parameter setting");
        var textBoxes = GetAllControls(form).OfType<TextBox>().ToList();
        textBoxes.Count(tb => !tb.ReadOnly).Should().Be(1); // Pump current only
        textBoxes.Count(tb => tb.ReadOnly).Should().Be(3);  // Bias, Laser current, Pulse width
    }

    [Fact]
    public void FormTemperatureCorrection_EnforcesIntegerInputsMaximizeEnabledAndAddsIntegerGridRows()
    {
        using var ws = new CustomWebSocketClient();
        using var form = new FormTemperatureCorrection(ws, "Manufacturer");

        form.Text.Should().Be("Temperature correction");
        form.MaximizeBox.Should().BeTrue();
        form.WindowState.Should().Be(FormWindowState.Maximized);
        form.MinimumSize.Width.Should().BeGreaterThanOrEqualTo(880);
        form.MinimumSize.Height.Should().BeGreaterThanOrEqualTo(600);

        var numericInputs = GetAllControls(form).OfType<NumericUpDown>().ToList();
        numericInputs.Should().HaveCount(2);
        numericInputs.Should().OnlyContain(n => n.DecimalPlaces == 0 && n.Increment == 1m);

        numericInputs[0].Value = 120; // position
        numericInputs[1].Value = 45;  // temp

        var btnAdd = GetAllControls(form).OfType<Button>().First(b => b.Text == "Add");
        var onClick = typeof(Button).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        onClick!.Invoke(btnAdd, new object[] { EventArgs.Empty });

        var dgv = GetAllControls(form).OfType<DataGridView>().Single();
        dgv.Rows.Count.Should().Be(1);
        dgv.Rows[0].Cells["ColPosition"].Value.Should().Be("120");
        dgv.Rows[0].Cells["ColTemp"].Value.Should().Be("45");
    }

    [Fact]
    public void ActiveAlarm_InitializesColumnsAndResetButton()
    {
        using var ws = new CustomWebSocketClient();
        var cfgMock = new Mock<IConfigurationService>();
        using var alarmForm = new ActiveAlarm(ws, cfgMock.Object);

        alarmForm.Text.Should().Be("Active Alarms");
        var dgv = GetAllControls(alarmForm).OfType<DataGridView>().Single();
        dgv.Columns.Cast<DataGridViewColumn>().Select(c => c.HeaderText)
            .Should().Contain(new[] { "Channel Name", "Zone Name", "Alarm Type", "Alarm Value", "Position (m)", "Time Stamp" });
        GetAllControls(alarmForm).OfType<Button>().Select(b => b.Text)
            .Should().Contain("Reset Alarm");
    }

    [Fact]
    public void AdminAndAtpForms_InitializeRequiredControlsWithoutNetworkDependencies()
    {
        using var ws = new CustomWebSocketClient();
        var channelClient = new ChannelClient(ws);
        var cfgMock = new Mock<IConfigurationService>();
        var tempMock = new Mock<ITemperatureDataService>();
        var sensorMock = new Mock<ISensorCommunicationService>();
        sensorMock.Setup(s => s.GetConfiguredPorts()).Returns(new List<FRCM.Models.PortInfo>());

        using var healthForm = new FormHealthThresholds(channelClient, "Manufacturer");
        healthForm.Text.Should().Be("Health Threshold Configuration");
        GetAllControls(healthForm).OfType<NumericUpDown>().Should().HaveCount(6);

        using var logForm = new FormLogConfiguration(channelClient, "Manufacturer");
        logForm.Text.Should().Be("Log Retention Configuration");
        GetAllControls(logForm).OfType<NumericUpDown>().Should().HaveCount(5);

        using var logFormAdmin = new FormLogConfiguration(channelClient, "Admin");
        GetAllControls(logFormAdmin).OfType<NumericUpDown>().Should().OnlyContain(n => n.Enabled);

        using var logFormUser = new FormLogConfiguration(channelClient, "User");
        GetAllControls(logFormUser).OfType<NumericUpDown>().Should().OnlyContain(n => !n.Enabled);

        using var atpForm = new AtpForm(cfgMock.Object, tempMock.Object, channelClient, sensorMock.Object);
        atpForm.Text.Should().Contain("ATP");
        GetAllControls(atpForm).OfType<Button>().Select(b => b.Text)
            .Should().Contain(new[] { "Run All Tests", "Start Periodic", "Clear Table", "Export PDF" });
    }
}
