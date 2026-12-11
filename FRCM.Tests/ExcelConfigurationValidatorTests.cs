using FluentAssertions;
using FRCM;
using FRCM.Models;
using FRCM.Services;
using Xunit;

namespace FRCM.Tests;

public class ExcelConfigurationValidatorTests
{
    private static ChannelBatch CreateValidChannel(int id = 1, bool enabled = true, int zones = 1) => new()
    {
        ChannelId = id,
        Name = $"Channel {id}",
        Enabled = enabled,
        Length = 1000,
        CorrectionLength = 10,
        ScanPeriod = 5,
        NumberOfZones = zones
    };

    private static ZoneInfo CreateValidZone(int chId = 1, int zoneId = 1, string name = "Zone 1", bool enabled = true) => new()
    {
        ChannelId = chId,
        ZoneId = zoneId,
        Name = name,
        Enabled = enabled,
        StartPoint = 0,
        EndPoint = 100,
        MaxTemp = 70,
        MinTemp = 10,
        PreAlarm = 55,
        RoRThreshold = 10,
        DeviationThreshold = 15,
        IsMaxTempEnabled = true,
        IsMinTempEnabled = true,
        IsPreAlarmEnabled = true,
        IsRateOfRiseEnabled = true,
        IsDeviationEnabled = true,
        AssignedRelayId = 12
    };

    [Fact]
    public void ValidateChannels_WithValidEnabledChannel_ReturnsNoErrors()
    {
        var channels = new List<ChannelBatch> { CreateValidChannel(1) };

        var errors = ExcelConfigurationValidator.ValidateChannels(channels);

        errors.Should().BeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public void ValidateChannels_InvalidChannelId_ReturnsError(int invalidId)
    {
        var ch = CreateValidChannel(invalidId);

        var errors = ExcelConfigurationValidator.ValidateChannels(new List<ChannelBatch> { ch });

        errors.Should().Contain(e => e.Contains("Invalid ChannelId"));
    }

    [Fact]
    public void ValidateChannels_MismatchedChannelName_ReturnsError()
    {
        var ch = CreateValidChannel(1);
        ch.Name = "Wrong Name";

        var errors = ExcelConfigurationValidator.ValidateChannels(new List<ChannelBatch> { ch });

        errors.Should().Contain(e => e.Contains("Expected 'Channel 1'"));
    }

    [Theory]
    [InlineData(0, 0, 5, 1, "Length must be greater than 0")]
    [InlineData(100001, 0, 5, 1, "Length exceeds 100000")]
    [InlineData(500, -1, 5, 1, "Correction Length cannot be negative")]
    [InlineData(500, 600, 5, 1, "Correction Length exceeds Channel Length")]
    [InlineData(500, 0, 0, 1, "Invalid Scan Period")]
    [InlineData(500, 0, 3601, 1, "Invalid Scan Period")]
    [InlineData(500, 0, 5, 0, "Number Of Zones must be at least 1")]
    [InlineData(500, 0, 5, 1001, "Number Of Zones exceeds limit")]
    public void ValidateChannels_OutOfRangeFields_ReturnsExpectedError(
        double length, double correction, int scanPeriod, int numZones, string expectedSubstring)
    {
        var ch = CreateValidChannel(1);
        ch.Length = length;
        ch.CorrectionLength = correction;
        ch.ScanPeriod = scanPeriod;
        ch.NumberOfZones = numZones;

        var errors = ExcelConfigurationValidator.ValidateChannels(new List<ChannelBatch> { ch });

        errors.Should().Contain(e => e.Contains(expectedSubstring));
    }

    [Fact]
    public void ValidateZones_WithValidZone_ReturnsNoErrors()
    {
        var channels = new List<ChannelBatch> { CreateValidChannel(1) };
        var zones = new List<ZoneInfo> { CreateValidZone(1, 1) };

        var errors = ExcelConfigurationValidator.ValidateZones(zones, channels);

        errors.Should().BeEmpty();
    }

    [Fact]
    public void ValidateZones_EnabledZoneOnDisabledChannel_ReturnsError()
    {
        var channels = new List<ChannelBatch> { CreateValidChannel(1, enabled: false) };
        var zones = new List<ZoneInfo> { CreateValidZone(1, 1, enabled: true) };

        var errors = ExcelConfigurationValidator.ValidateZones(zones, channels);

        errors.Should().Contain(e => e.Contains("Channel is disabled"));
    }

    [Fact]
    public void ValidateZones_ZoneSpanUnderOneMeterOrExceedsLength_ReturnsErrors()
    {
        var channels = new List<ChannelBatch> { CreateValidChannel(1) };
        var shortZone = CreateValidZone(1, 1, "Short");
        shortZone.StartPoint = 10;
        shortZone.EndPoint = 10.5;

        var longZone = CreateValidZone(1, 2, "Long");
        longZone.StartPoint = 100;
        longZone.EndPoint = 1500;

        var errors = ExcelConfigurationValidator.ValidateZones(new List<ZoneInfo> { shortZone, longZone }, channels);

        errors.Should().Contain(e => e.Contains("at least 1 meter"));
        errors.Should().Contain(e => e.Contains("exceeds Channel Length"));
    }

    [Fact]
    public void ValidateZones_InvalidTemperatureOrderingAndRelayRange_ReturnsErrors()
    {
        var channels = new List<ChannelBatch> { CreateValidChannel(1) };
        var z = CreateValidZone(1, 1);
        z.MinTemp = 50;
        z.MaxTemp = 40;       // Max <= Min
        z.PreAlarm = 45;      // >= Max and <= Min
        z.AssignedRelayId = 5; // Reserved (< 12)

        var errors = ExcelConfigurationValidator.ValidateZones(new List<ZoneInfo> { z }, channels);

        errors.Should().Contain(e => e.Contains("MaxTemp must be greater than MinTemp"));
        errors.Should().Contain(e => e.Contains("PreAlarm must be less than MaxTemp"));
        errors.Should().Contain(e => e.Contains("PreAlarm must be greater than MinTemp"));
        errors.Should().Contain(e => e.Contains("between 12 and 48"));
    }

    [Fact]
    public void ValidateDuplicateAndOverlapChecks_FlagConflictsAccurately()
    {
        var channels = new List<ChannelBatch>
        {
            CreateValidChannel(1, true, 1),
            CreateValidChannel(1, true, 1)
        };
        var z1 = CreateValidZone(1, 1, "Pump Room");
        var z2 = CreateValidZone(1, 1, " pump room ");

        ExcelConfigurationValidator.ValidateDuplicateChannelIds(channels).Should().ContainSingle();
        ExcelConfigurationValidator.ValidateDuplicateZoneIds(new List<ZoneInfo> { z1, z2 }).Should().ContainSingle();
        ExcelConfigurationValidator.ValidateDuplicateZoneNames(new List<ZoneInfo> { z1, z2 }).Should().ContainSingle();
        ExcelConfigurationValidator.ValidateZoneOverlaps(new List<ZoneInfo> { z1, z2 }).Should().ContainSingle();
        ExcelConfigurationValidator.ValidateZoneCountConsistency(
            new List<ChannelBatch> { CreateValidChannel(1, true, 1) },
            new List<ZoneInfo> { z1, z2 })
            .Should().Contain(e => e.Contains("exceed allowed NumberOfZones"));
    }
}
