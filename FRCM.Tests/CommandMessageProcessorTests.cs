using System.Text.Json;
using FluentAssertions;
using FRCM.Services;
using Xunit;

namespace FRCM.Tests;

public class CommandMessageProcessorTests
{
    [Fact]
    public async Task Enqueue_AllSupportedBroadcastMessageTypes_InvokesMatchingEvents()
    {
        using var processor = new CommandMessageProcessor(maxQueueSize: 50);

        var received = new HashSet<string>();
        var allDone = new TaskCompletionSource();

        void Mark(string name)
        {
            lock (received)
            {
                received.Add(name);
                if (received.Count == 13)
                    allDone.TrySetResult();
            }
        }

        processor.OnHealthStatus += _ => Mark("health_status");
        processor.OnZoneStateUpdate += _ => Mark("zone_state_update");
        processor.OnAlarmTriggered += _ => Mark("alarm_triggered");
        processor.OnAlarmCleared += _ => Mark("alarm_cleared");
        processor.OnAlarmAutoCleared += _ => Mark("alarm_auto_cleared");
        processor.OnRelayStateUpdate += _ => Mark("relay_state_update");
        processor.OnChannelConfigUpdated += _ => Mark("channel_config_updated");
        processor.OnActiveAlarmSnapshot += _ => Mark("active_alarm_snapshot");
        processor.OnAllAlarmsCleared += _ => Mark("all_alarms_cleared");
        processor.OnHealthFaultDetected += _ => Mark("health_fault_detected");
        processor.OnHealthFaultCleared += _ => Mark("health_fault_cleared");
        processor.OnMeasurementStarted += _ => Mark("measurement_started");
        processor.OnMeasurementStopped += _ => Mark("measurement_stopped");

        string[] messageTypes =
        {
            "health_status",
            "zone_state_broadcast",
            "alarm_triggered",
            "alarm_cleared",
            "alarm_auto_cleared",
            "relay_state_changed",
            "channel_config_updated",
            "active_alarm_snapshot",
            "all_alarms_cleared",
            "health_fault_detected",
            "health_fault_cleared",
            "measurement_started",
            "measurement_stopped"
        };

        foreach (var type in messageTypes)
        {
            string json = JsonSerializer.Serialize(new { MessageType = type, Payload = new { ok = true } });
            processor.Enqueue(json).Should().BeTrue();
        }

        var finished = await Task.WhenAny(allDone.Task, Task.Delay(3000));
        finished.Should().Be(allDone.Task);
        received.Should().HaveCount(13);
    }

    [Fact]
    public async Task Enqueue_SkipsResponsesAndLiveTempData_RoutesUnknownToOnOtherMessage()
    {
        using var processor = new CommandMessageProcessor();
        var otherTcs = new TaskCompletionSource<string>();
        processor.OnOtherMessage += (msgType, _) => otherTcs.TrySetResult(msgType);

        processor.Enqueue("""{"MessageType":"GetSystemConfig_response","Payload":{}}""").Should().BeTrue();
        processor.Enqueue("""{"MessageType":"live_temperature_data","Payload":{}}""").Should().BeTrue();
        processor.Enqueue("""{"MessageType":"custom_notice","Payload":{"v":1}}""").Should().BeTrue();

        var winner = await Task.WhenAny(otherTcs.Task, Task.Delay(2000));
        winner.Should().Be(otherTcs.Task);
        (await otherTcs.Task).Should().Be("custom_notice");
    }

    [Fact]
    public async Task Enqueue_MalformedJson_IncrementsParseErrorsWithoutCrashingLoop()
    {
        using var processor = new CommandMessageProcessor();
        var okTcs = new TaskCompletionSource();
        processor.OnMeasurementStarted += _ => okTcs.TrySetResult();

        processor.Enqueue("").Should().BeFalse();
        processor.Enqueue("{invalid json").Should().BeTrue();
        processor.Enqueue("""{"MessageType":"measurement_started","Payload":{}}""").Should().BeTrue();

        var winner = await Task.WhenAny(okTcs.Task, Task.Delay(2000));
        winner.Should().Be(okTcs.Task);
        processor.ParseErrors.Should().BeGreaterOrEqualTo(1);
    }
}
