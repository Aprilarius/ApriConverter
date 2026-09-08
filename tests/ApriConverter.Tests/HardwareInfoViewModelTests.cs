using ApriConverter.App.ViewModels;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FakeHardwareInfoProvider : IHardwareInfoProvider
{
    public HardwareInfo GetHardwareInfo() => new("Intel Core i7-12700K", new[] { "NVIDIA GeForce RTX 3070" }, 17_179_869_184, 20);
}

public class HardwareInfoViewModelTests
{
    [Fact]
    public void Constructor_PopulatesFieldsFromProvider()
    {
        var vm = new HardwareInfoViewModel(new FakeHardwareInfoProvider());

        vm.CpuName.Should().Be("Intel Core i7-12700K");
        vm.GpuNames.Should().Be("NVIDIA GeForce RTX 3070");
        vm.TotalRam.Should().Be("16.0 ГБ");
    }
}
