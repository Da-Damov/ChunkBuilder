using System;
using ChunkBuilder;
using Xunit;

namespace ChunkBuilder.Core.Tests;

public class GenerationThreadsTests
{
    [Fact]
    public void ResolveThreads_ZeroMeansAllCores()
    {
        int cpu = Math.Max(1, Environment.ProcessorCount);
        int expected = OperatingSystem.IsAndroid() ? Math.Min(cpu, 4) : cpu;

        Assert.Equal(expected, GenerateOperation.MaxThreads);
        Assert.Equal(expected, GenerateOperation.ResolveThreads(0));
        Assert.Equal(expected, GenerateOperation.ResolveThreads(-3));
        Assert.Equal(1, GenerateOperation.ResolveThreads(1));
        Assert.Equal(expected, GenerateOperation.ResolveThreads(expected + 99));
    }

    [Fact]
    public void Settings_ClampThreadsToTheSameBoundAndKeepZero()
    {
        using var world = TestWorld.Create("threads-settings");
        var service = new SettingsService(new ConfigPaths(world.Root));

        service.Update(settings => settings.GenerationThreads = GenerateOperation.MaxThreads + 50);
        Assert.Equal(GenerateOperation.MaxThreads, service.GetCurrent().GenerationThreads);

        service.Update(settings => settings.GenerationThreads = 0);
        Assert.Equal(0, service.GetCurrent().GenerationThreads);
    }
}
