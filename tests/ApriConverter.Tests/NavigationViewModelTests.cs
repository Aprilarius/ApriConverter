using ApriConverter.App.ViewModels;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class NavigationViewModelTests
{
    [Fact]
    public void CurrentSection_SetToEdit_UpdatesIsEditActiveAndClearsOthers()
    {
        var vm = new NavigationViewModel();

        vm.CurrentSection = AppSection.Edit;

        vm.IsEditActive.Should().BeTrue();
        vm.IsConvertActive.Should().BeFalse();
        vm.IsHistoryActive.Should().BeFalse();
        vm.IsSettingsActive.Should().BeFalse();
    }

    [Fact]
    public void CurrentSection_SetToCompress_UpdatesIsCompressActiveAndClearsOthers()
    {
        var vm = new NavigationViewModel();

        vm.CurrentSection = AppSection.Compress;

        vm.IsCompressActive.Should().BeTrue();
        vm.IsConvertActive.Should().BeFalse();
        vm.IsHistoryActive.Should().BeFalse();
        vm.IsSettingsActive.Should().BeFalse();
        vm.IsEditActive.Should().BeFalse();
    }
}
