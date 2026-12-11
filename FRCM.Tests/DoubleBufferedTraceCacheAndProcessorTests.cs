using FireRakshak.FRMC.Core.Models;
using FluentAssertions;
using FRCM.Services;
using Xunit;

namespace FRCM.Tests;

public class DoubleBufferedTraceCacheAndProcessorTests
{
    [Fact]
    public void TraceCache_UpdateAndFindNearest_WorksAcrossBoundsAndInterior()
    {
        var cache = new DoubleBufferedTraceCache();
        cache.FrontBuffer.Count.Should().Be(0);

        var snapshot = cache.Update(
            new[] { 10.0, 20.0, 30.0, 40.0 },
            new[] { 22.0, 48.0, 31.0, 25.0 });

        snapshot.Count.Should().Be(4);
        snapshot.MinDistance.Should().Be(10.0);
        snapshot.MaxDistance.Should().Be(40.0);
        snapshot.MinTemperature.Should().Be(22.0);
        snapshot.MaxTemperature.Should().Be(48.0);

        snapshot.FindNearest(0.0).Should().Be((10.0, 22.0, 0));
        snapshot.FindNearest(100.0).Should().Be((40.0, 25.0, 3));
        snapshot.FindNearest(20.0).Should().Be((20.0, 48.0, 1));
        snapshot.FindNearest(28.0).Should().Be((30.0, 31.0, 2));

        cache.Clear();
        cache.FrontBuffer.Count.Should().Be(0);
    }

    [Fact]
    public async Task TemperatureDataProcessor_ProcessesBatchAndStopsAfterDispose()
    {
        var tcs = new TaskCompletionSource<(int ChannelId, List<TemperatureDataPoint> Points)>();
        using var processor = new TemperatureDataProcessor((ch, pts) =>
        {
            tcs.TrySetResult((ch, pts));
        }, minUpdateIntervalMs: 0, maxQueueSize: 5);

        bool accepted = processor.Enqueue(3, new List<TemperaturePoint>
        {
            new() { Position = 5.0, Temperature = 33.5 },
            new() { Position = 10.0, Temperature = 34.0 }
        });

        accepted.Should().BeTrue();

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(2000));
        completed.Should().Be(tcs.Task);
        var (channelId, points) = await tcs.Task;
        channelId.Should().Be(3);
        points.Should().HaveCount(2);
        points[0].Temperature.Should().BeApproximately(33.5, 0.001);

        processor.Dispose();
        processor.Enqueue(3, new List<TemperaturePoint>()).Should().BeFalse();
    }
}
