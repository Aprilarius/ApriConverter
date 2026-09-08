using ApriConverter.App.Services;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class WmiHardwareInfoProviderTests
{
    [Fact]
    public void GetHardwareInfo_OnThisMachine_ReturnsNonEmptyCpuAndPositiveRam()
    {
        var provider = new WmiHardwareInfoProvider();

        var info = provider.GetHardwareInfo();

        info.CpuName.Should().NotBeNullOrWhiteSpace();
        info.TotalRamBytes.Should().BeGreaterThan(0);
        info.LogicalProcessorCount.Should().BeGreaterThan(0);
    }
}
