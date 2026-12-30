using SoundManager.Windows;

namespace SoundManager.Windows.Tests;

public sealed class MonitorTests
{
    [Fact]
    public void StatusDistinguishesDisconnectedStalledAndRecoveringOutputs()
    {
        var health = new OutputHealth();
        Assert.Equal("연결 대기", health.Update(new(false,0,0,0), 100));
        Assert.Equal("출력 중", health.Update(new(true,1,0,0), 200));
        Assert.True(health.Running);
        Assert.Equal("출력 응답 대기", health.Update(new(true,1,0,0), 900));
        Assert.False(health.Running);
        Assert.Contains("끊김", health.Update(new(true,2,1,0), 950));
        Assert.Equal("출력 중", health.Update(new(true,250,1,0), 3200));
        Assert.Equal("연결 대기", health.Update(new(false,250,1,0), 3300));
    }

    [Fact]
    public Task GraphReflectsRecentMixAndDropsOldSignals() => BackgroundLifetimeTests.OnDesktop(() =>
    {
        var graph = new LevelGraph();
        Assert.Equal(0, LevelGraph.HeightRatio(0));
        Assert.Equal(1, LevelGraph.HeightRatio(1));
        Assert.Equal(0.5, LevelGraph.HeightRatio(Math.Pow(10, -1.5)), 5);
        graph.Append([new(1, 0.5f)]);
        Assert.True(graph.HasSignal);
        graph.Append(new Level[500]);
        Assert.False(graph.HasSignal);
        Assert.Contains("−∞", graph.Reading);
        graph.Clear();
        Assert.Empty(graph.Reading);
        return Task.CompletedTask;
    });
}
