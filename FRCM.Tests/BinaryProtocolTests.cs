using System.Buffers.Binary;
using System.Text;
using FluentAssertions;
using FRCM.Services;
using Xunit;

namespace FRCM.Tests;

public class BinaryProtocolTests
{
    [Fact]
    public void ParseTemperatureData_FullFrame_DecodesPositionsAndTemperatures()
    {
        var utcTime = new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);
        double startPos = 10.0;
        double spacing = 0.5;
        float[] temps = { 25.5f, 30.25f, 41.0f };

        var buffer = new byte[33 + temps.Length * 4];
        buffer[0] = BinaryProtocol.MSG_TEMP_FULL;
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(1), 2);
        BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(5), utcTime.Ticks);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(13), temps.Length);
        BitConverter.TryWriteBytes(buffer.AsSpan(17), startPos);
        BitConverter.TryWriteBytes(buffer.AsSpan(25), spacing);
        for (int i = 0; i < temps.Length; i++)
        {
            BitConverter.TryWriteBytes(buffer.AsSpan(33 + i * 4), temps[i]);
        }

        var msg = BinaryProtocol.ParseTemperatureData(buffer);

        msg.ChannelId.Should().Be(2);
        msg.Timestamp.Should().Be(utcTime);
        msg.IsDelta.Should().BeFalse();
        msg.Points.Should().HaveCount(3);
        msg.Points[0].Position.Should().BeApproximately(10.0, 0.0001);
        msg.Points[1].Position.Should().BeApproximately(10.5, 0.0001);
        msg.Points[2].Position.Should().BeApproximately(11.0, 0.0001);
        msg.Points[2].Temperature.Should().BeApproximately(41.0, 0.001);
    }

    [Fact]
    public void ParseTemperatureData_DeltaFrame_DecodesIndicesAndTemperatures()
    {
        var utcTime = new DateTime(2026, 12, 8, 10, 5, 0, DateTimeKind.Utc);
        var buffer = new byte[17 + 2 * 6];
        buffer[0] = BinaryProtocol.MSG_TEMP_DELTA;
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(1), 4);
        BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(5), utcTime.Ticks);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(13), 2);

        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(17), 5);
        BitConverter.TryWriteBytes(buffer.AsSpan(19), 52.75f);

        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(23), 12);
        BitConverter.TryWriteBytes(buffer.AsSpan(25), 61.5f);

        var msg = BinaryProtocol.ParseTemperatureData(buffer);

        msg.ChannelId.Should().Be(4);
        msg.IsDelta.Should().BeTrue();
        msg.DeltaIndices.Should().Equal((ushort)5, (ushort)12);
        msg.Points[0].Temperature.Should().BeApproximately(52.75, 0.001);
        msg.Points[1].Temperature.Should().BeApproximately(61.5, 0.001);
    }

    [Fact]
    public void ParseZoneBatch_DecodesFlagsMetricsAndFallbackName()
    {
        var utcTime = new DateTime(2026, 12, 8, 10, 10, 0, DateTimeKind.Utc);
        byte[] nameBytes = Encoding.UTF8.GetBytes("Cable Tray");

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);

        bw.Write(BinaryProtocol.MSG_ZONE_BATCH);
        bw.Write(1); // ChannelId
        bw.Write(utcTime.Ticks);
        bw.Write(0); // BatchIndex
        bw.Write(1); // TotalBatches
        bw.Write(2); // ZoneCount

        // Zone 1 (explicit name + multiple alarm flags)
        bw.Write(1);
        bw.Write((byte)nameBytes.Length);
        bw.Write(nameBytes);
        bw.Write(100f); // Start
        bw.Write(200f); // End
        bw.Write(35.5f); // Avg
        bw.Write(68.2f); // Max
        bw.Write(24.1f); // Min
        bw.Write(6.5f);  // RoR
        bw.Write(12.0f); // Deviation
        bw.Write(145.5f); // MaxTempPos
        byte flags = BinaryProtocol.FLAG_ENABLED | BinaryProtocol.FLAG_ACTIVE_ALARM |
                     BinaryProtocol.FLAG_MAX_ALARM | BinaryProtocol.FLAG_ROR_ALARM;
        bw.Write(flags);
        bw.Write(utcTime.Ticks);

        // Zone 2 (empty name -> fallback "Zone 7")
        bw.Write(7);
        bw.Write((byte)0);
        bw.Write(200f);
        bw.Write(300f);
        bw.Write(25f);
        bw.Write(26f);
        bw.Write(24f);
        bw.Write(0f);
        bw.Write(2f);
        bw.Write(250f);
        bw.Write(BinaryProtocol.FLAG_ENABLED);
        bw.Write(utcTime.Ticks);

        var batch = BinaryProtocol.ParseZoneBatch(ms.ToArray());

        batch.ChannelId.Should().Be(1);
        batch.Zones.Should().HaveCount(2);

        batch.Zones[0].Name.Should().Be("Cable Tray");
        batch.Zones[0].Enabled.Should().BeTrue();
        batch.Zones[0].ActiveAlarm.Should().BeTrue();
        batch.Zones[0].MaxAlarm.Should().BeTrue();
        batch.Zones[0].RorAlarm.Should().BeTrue();
        batch.Zones[0].MinAlarm.Should().BeFalse();
        batch.Zones[0].Max.Should().BeApproximately(68.2f, 0.001f);

        batch.Zones[1].Name.Should().Be("Zone 7");
        batch.Zones[1].ActiveAlarm.Should().BeFalse();
    }
}
