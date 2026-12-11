using FluentAssertions;
using FRCM.Models;
using FRCM.Services;
using Xunit;

namespace FRCM.Tests;

public class SensorProtocolCodecAndCommTests
{
    [Fact]
    public void CreateTemperatureRequest_DeduplicatesIdsAndSetsValidFraming()
    {
        byte[] packet = SensorProtocolCodec.CreateTemperatureRequest(new byte[] { 1, 2, 1, 3 });

        packet[0].Should().Be(SensorProtocolCodec.START_BYTE_1);
        packet[1].Should().Be(SensorProtocolCodec.START_BYTE_2);
        packet[2].Should().Be((byte)SensorMessageType.TemperatureRequest);
        packet[5].Should().Be(3); // Distinct count
        packet[^2].Should().Be(SensorProtocolCodec.END_BYTE_1);
        packet[^1].Should().Be(SensorProtocolCodec.END_BYTE_2);

        SensorProtocolCodec.TryValidateFrame(packet, out var msgType, out byte count, out _, out _)
            .Should().BeTrue();
        msgType.Should().Be(SensorMessageType.TemperatureRequest);
        count.Should().Be(3);
    }

    [Fact]
    public void EncodeAndDecodeDataPacket_PreservesPositiveAndNegativeTemperatures()
    {
        var input = new List<SensorReading>
        {
            new() { SensorId = 1, Temperature = 25.43 },
            new() { SensorId = 2, Temperature = -12.34 }
        };

        byte[] frame = SensorProtocolCodec.EncodeDataPacket(SensorMessageType.TemperatureResponse, input);
        var decoded = SensorProtocolCodec.DecodeTemperatureResponse(frame);

        decoded.Should().HaveCount(2);
        decoded[0].SensorId.Should().Be(1);
        decoded[0].Temperature.Should().BeApproximately(25.43, 0.001);
        decoded[1].SensorId.Should().Be(2);
        decoded[1].Temperature.Should().BeApproximately(-12.34, 0.001);
    }

    [Fact]
    public void TryValidateFrame_RejectsCorruptedChecksumOrShortFrame()
    {
        byte[] valid = SensorProtocolCodec.CreateStartPeriodic(new byte[] { 1, 2 });
        byte[] corrupted = (byte[])valid.Clone();
        corrupted[^3] ^= 0xFF; // Corrupt checksum LSB

        SensorProtocolCodec.TryValidateFrame(corrupted, out _, out _, out _, out _).Should().BeFalse();
        SensorProtocolCodec.TryValidateFrame(new byte[5], out _, out _, out _, out _).Should().BeFalse();
    }

    [Fact]
    public async Task SensorCommunicationService_SimulationMode_ConnectsReadsAndDisconnects()
    {
        var service = new SensorCommunicationService();

        service.GetConfiguredPorts().Should().HaveCount(3);
        (await service.ConnectAsync("")).Should().BeFalse();
        (await service.ConnectAsync("COM_NONEXISTENT_999")).Should().BeFalse();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.RequestTemperaturesAsync(new byte[] { 1 }));

        bool connected = await service.ConnectAsync("SIM");
        connected.Should().BeTrue();
        service.IsConnected.Should().BeTrue();
        service.ConnectedPort.Should().Be("SIM");

        var readings = await service.RequestTemperaturesAsync(new byte[] { 1, 2 });
        readings.Should().HaveCount(2);
        readings[0].Temperature.Should().BeApproximately(25.43, 0.01);
        readings[1].Temperature.Should().BeApproximately(26.10, 0.01);

        await service.DisconnectAsync();
        service.IsConnected.Should().BeFalse();
    }
}
