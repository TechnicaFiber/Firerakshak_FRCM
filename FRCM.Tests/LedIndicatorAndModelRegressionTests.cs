using System.Drawing;
using System.Windows.Forms;
using FluentAssertions;
using FRCM.Models;
using FRCM.Services;
using FRCM.View;
using Xunit;

namespace FRCM.Tests;

public class LedIndicatorAndModelRegressionTests
{
    [Fact]
    public void LedIndicator_ChangingBulbStateAndColor_KeepsBackgroundTransparent()
    {
        // Regression test for Safety LED grey-square background bug:
        // Turning LED off/grey or switching between Green/Red must NOT paint BackColor.
        using var led = new LedIndicator();

        led.BackColor.Should().Be(Color.Transparent);
        led.IsOn.Should().BeFalse();
        led.LedColor.Should().Be(Color.Gray);

        led.IsOn = true;
        led.LedColor = Color.LimeGreen;
        led.BackColor.Should().Be(Color.Transparent);

        led.IsOn = false;
        led.LedColor = Color.Gray;
        led.BackColor.Should().Be(Color.Transparent);

        led.IsOn = true;
        led.LedColor = Color.Red;
        led.BackColor.Should().Be(Color.Transparent);
    }

    [Fact]
    public void FontSizeHelper_UpdatesFormAndNestedLabelProportionally()
    {
        using var form = new Form();
        var lbl = new Label { Font = new Font("Segoe UI", 10f) };
        form.Controls.Add(lbl);

        float baseline = lbl.Font.Size;
        FontSizeHelper.UpdateControlRecursive(form, 1.5f);

        lbl.Font.Size.Should().BeApproximately(baseline * 1.5f, 0.05f);
    }

    [Fact]
    public void SystemConfiguration_DefaultThresholdsAndIntervals_MatchSpecification()
    {
        var cfg = new SystemConfiguration();

        cfg.NumberOfRelays.Should().Be(8);
        cfg.MaxZonesPerChannel.Should().Be(10);
        cfg.DtsPollingInterval.Should().Be(6000);
        cfg.RateOfRiseWindowSeconds.Should().Be(60);
        cfg.DtsPointResolutionMeters.Should().Be(0.4);
        cfg.CpuLoadThreshold.Should().Be(90.0);
        cfg.MemoryLoadThreshold.Should().Be(90.0);
        cfg.DtsModuleTempHighThreshold.Should().Be(70.0);
        cfg.DtsModuleTempLowThreshold.Should().Be(-10.0);
        cfg.LogRetentionEnabled.Should().BeTrue();
        cfg.LogMaxAgeDays.Should().Be(14);
        cfg.MinimumLogLevel.Should().Be("Information");
    }

    [Theory]
    [InlineData(0, "None")]
    [InlineData(1, "DTS Communication Lost")]
    [InlineData(2, "DTS Temperature High")]
    [InlineData(3, "DTS Temperature Low")]
    [InlineData(4, "CPU Load High")]
    [InlineData(5, "Memory Load High")]
    [InlineData(6, "Disk Space Low")]
    [InlineData(7, "Laser Off")]
    [InlineData(99, "System Fault")]
    public void SystemHealthFaultInfo_MapsFaultTypeCodesToReadableNames(int faultType, string expectedName)
    {
        var fault = new SystemHealthFaultInfo { FaultType = faultType };

        fault.FaultTypeName.Should().Be(expectedName);
    }
}
