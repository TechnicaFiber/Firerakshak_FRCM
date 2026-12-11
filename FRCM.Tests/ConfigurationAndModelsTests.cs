using System.Windows.Forms;
using FluentAssertions;
using FRCM;
using FRCM.Models;
using FRCM.Services;
using Xunit;

namespace FRCM.Tests;

public class ConfigurationAndModelsTests
{
    [Fact]
    public void ConfigurationService_PrefersStagedOverGlobal_AndClearAllZonesInitializes8Channels()
    {
        using var ws = new CustomWebSocketClient();
        var channelClient = new ChannelClient(ws);
        var configService = new ConfigurationService(channelClient);

        var globalZone = new ZoneInfo { ChannelId = 1, ZoneId = 1, Name = "Global Zone" };
        var stagedZone = new ZoneInfo { ChannelId = 1, ZoneId = 1, Name = "Staged Zone" };

        configService.GetZones()["Channel 1"] = new List<ZoneInfo> { globalZone };
        configService.GetZoneConfig("Channel 1").Should().ContainSingle(z => z.Name == "Global Zone");

        configService.GetStagedZones()["Channel 1"] = new List<ZoneInfo> { stagedZone };
        configService.GetZoneConfig("Channel 1").Should().ContainSingle(z => z.Name == "Staged Zone");

        configService.ClearAllZones();

        configService.GetZones().Should().HaveCount(8);
        for (int i = 1; i <= 8; i++)
        {
            configService.GetZones()[$"Channel {i}"].Should().BeEmpty();
        }
    }

    [Fact]
    public void ZoneAndRelayModels_ExposeExpectedDefaultsAndCompositeIdentifiers()
    {
        var zone = new ZoneInfo
        {
            ChannelId = 3,
            ZoneId = 7,
            Name = "Transformer Bay",
            StartPoint = 120,
            EndPoint = 260,
            AssignedRelayId = 18
        };
        zone.CompositeZoneId.Should().Be("3.7");

        var relay = new RelayStateInfo
        {
            RelayId = 12,
            IsOn = true,
            ControlSource = RelayControlSource.Manual,
            AssignedChannelId = 3,
            AssignedZoneId = 7
        };
        relay.LastChangedBy.Should().Be("System");
        relay.ControlSource.Should().Be(RelayControlSource.Manual);

        var zoneState = new ZoneStateInfo
        {
            ZoneId = 7,
            ActiveAlarm = true,
            MaxAlarm = true,
            AverageTemperature = 42.5,
            RateOfRise = 6.2,
            Deviation = 8.4
        };
        zoneState.ActiveAlarm.Should().BeTrue();
        zoneState.MaxAlarm.Should().BeTrue();
    }

    [Fact]
    public void AlarmConfigurationForm_InitializesIndicesMappingsAndSupportsAddingNewIndex()
    {
        var zones = new Dictionary<string, List<ZoneInfo>>
        {
            ["Channel 1"] = new()
            {
                new ZoneInfo { ChannelId = 1, ZoneId = 1, Name = "Zone 1", StartPoint = 0, EndPoint = 100, Enabled = true }
            }
        };
        var indices = new List<AlarmIndex>
        {
            new()
            {
                Id = 1,
                Name = "Default",
                Threshold = new AlarmThreshold { UseMax = true, Max = 75 }
            }
        };
        var mappings = new List<AlarmMapping>
        {
            new() { Channel = "Channel 1", ZoneName = "Zone 1", RelayIndex = 12, StartMeter = 0, StopMeter = 100, AlarmIndexId = 1, Active = true }
        };

        using var form = new AlarmConfigurationForm(zones, indices, mappings);

        var lb = form.Controls.OfType<ListBox>().First();
        var dgv = form.Controls.OfType<DataGridView>().First();
        var btnAdd = form.Controls.OfType<Button>().First(b => b.Text == "Add Index");

        lb.Items.Count.Should().Be(1);
        dgv.Rows.Count.Should().Be(1);

        var onClick = typeof(Button).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        onClick!.Invoke(btnAdd, new object[] { EventArgs.Empty });
        lb.Items.Count.Should().Be(2);
    }
}
