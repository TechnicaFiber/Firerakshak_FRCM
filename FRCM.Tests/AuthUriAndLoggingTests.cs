using System.Text.Json;
using FluentAssertions;
using Moq;
using Xunit;

namespace FRCM.Tests;

public class AuthUriAndLoggingTests
{
    [Theory]
    [InlineData(0, "User")]
    [InlineData(1, "Admin")]
    [InlineData(2, "Manufacturer")]
    [InlineData(99, "User")]
    public void UserInfo_RoleName_MapsIntegerCodesCorrectly(int roleCode, string expectedName)
    {
        var user = new UserInfo { Username = "tester", Role = roleCode };
        user.RoleName.Should().Be(expectedName);
    }

    [Fact]
    public void CustomWebSocketClient_SessionState_InitializesDisconnectedWithNoStoredSession()
    {
        using var client = new CustomWebSocketClient();

        client.HasValidToken().Should().BeFalse();
        client.IsConnected.Should().BeFalse();
        client.GetStoredUsername().Should().BeNull();
        client.GetStoredRole().Should().BeNull();

        client.ClearStoredToken();
        client.HasValidToken().Should().BeFalse();
    }

    [Fact]
    public async Task TemperatureDataService_SkipsConnectIfAlreadyConnected_AndProcessesLiveMessage()
    {
        var wsMock = new Mock<IWebSocketClient>();
        wsMock.SetupGet(w => w.IsConnected).Returns(true);
        var authMock = new Mock<IAuthService>();
        var loggerMock = new Mock<ILogger>();

        var service = new TemperatureDataService(wsMock.Object, authMock.Object, loggerMock.Object);

        await service.StartReceivingData("admin", "pass");
        authMock.Verify(a => a.GetTokenAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);

        int? updatedZone = null;
        service.TemperatureDataUpdated += (_, args) => updatedZone = args.ZoneId;

        string json = JsonSerializer.Serialize(new
        {
            MessageType = "live_temperature_data",
            Payload = new
            {
                type = "temperatureData",
                ZoneId = 2,
                data = new[]
                {
                    new { Position = 10.0, Temperature = 28.5 },
                    new { Position = 20.0, Temperature = 31.0 }
                }
            }
        });

        wsMock.Raise(w => w.MessageReceived += null!, wsMock.Object, json);

        updatedZone.Should().Be(2);
        var pts = service.GetChannelData(2);
        pts.Should().NotBeNull();
        pts!.Should().HaveCount(2);
        pts![0].Temperature.Should().BeApproximately(28.5, 0.001);
    }

    [Fact]
    public void FileLogger_WritesLogLinesAndHandlesInvalidPathsSafely()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"frcm_test_{Guid.NewGuid():N}.log");
        try
        {
            var logger = new FileLogger(tempFile);
            logger.Log("Test message from automated test");

            File.Exists(tempFile).Should().BeTrue();
            File.ReadAllText(tempFile).Should().Contain("Test message from automated test");

            // Invalid path should fall back to Console without throwing
            var badLogger = new FileLogger(Path.Combine(Path.GetTempPath(), "missing_dir_xyz", "nested", "bad.log"));
            Action act = () => badLogger.Log("Should not throw");
            act.Should().NotThrow();
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }
}
