using ApriConverter.Core;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class HardwareAccelSelectorTests
{
    [Fact]
    public void Select_GpuDisabled_ReturnsNull()
    {
        var result = HardwareAccelSelector.Select(
            VideoCodec.H264, gpuAccelerationEnabled: false, preferredHardwareAccel: "Auto",
            availableEncoders: new[] { HardwareEncoderKind.NvencH264 });

        result.Should().BeNull();
    }

    [Fact]
    public void Select_PreferredNone_ReturnsNull()
    {
        var result = HardwareAccelSelector.Select(
            VideoCodec.H264, gpuAccelerationEnabled: true, preferredHardwareAccel: "None",
            availableEncoders: new[] { HardwareEncoderKind.NvencH264 });

        result.Should().BeNull();
    }

    [Fact]
    public void Select_NonH264OrH265Codec_ReturnsNull()
    {
        var result = HardwareAccelSelector.Select(
            VideoCodec.Vp9, gpuAccelerationEnabled: true, preferredHardwareAccel: "Auto",
            availableEncoders: new[] { HardwareEncoderKind.NvencH264 });

        result.Should().BeNull();
    }

    [Fact]
    public void Select_AutoWithNvencAvailable_PrefersNvencOverQsvAndAmf()
    {
        var result = HardwareAccelSelector.Select(
            VideoCodec.H264, gpuAccelerationEnabled: true, preferredHardwareAccel: "Auto",
            availableEncoders: new[] { HardwareEncoderKind.AmfH264, HardwareEncoderKind.QsvH264, HardwareEncoderKind.NvencH264 });

        result.Should().Be(HardwareEncoderKind.NvencH264);
    }

    [Fact]
    public void Select_AutoWithOnlyQsvAvailable_ReturnsQsv()
    {
        var result = HardwareAccelSelector.Select(
            VideoCodec.H264, gpuAccelerationEnabled: true, preferredHardwareAccel: "Auto",
            availableEncoders: new[] { HardwareEncoderKind.QsvH264 });

        result.Should().Be(HardwareEncoderKind.QsvH264);
    }

    [Fact]
    public void Select_AutoWithNothingAvailable_ReturnsNull()
    {
        var result = HardwareAccelSelector.Select(
            VideoCodec.H264, gpuAccelerationEnabled: true, preferredHardwareAccel: "Auto",
            availableEncoders: Array.Empty<HardwareEncoderKind>());

        result.Should().BeNull();
    }

    [Fact]
    public void Select_H265Codec_UsesHevcVariants()
    {
        var result = HardwareAccelSelector.Select(
            VideoCodec.H265, gpuAccelerationEnabled: true, preferredHardwareAccel: "Auto",
            availableEncoders: new[] { HardwareEncoderKind.NvencHevc });

        result.Should().Be(HardwareEncoderKind.NvencHevc);
    }

    [Fact]
    public void Select_ExplicitVendorAvailable_ReturnsThatVendor()
    {
        var result = HardwareAccelSelector.Select(
            VideoCodec.H264, gpuAccelerationEnabled: true, preferredHardwareAccel: "QuickSync",
            availableEncoders: new[] { HardwareEncoderKind.NvencH264, HardwareEncoderKind.QsvH264 });

        result.Should().Be(HardwareEncoderKind.QsvH264);
    }

    [Fact]
    public void Select_ExplicitVendorNotAvailable_ReturnsNullRatherThanADifferentVendor()
    {
        var result = HardwareAccelSelector.Select(
            VideoCodec.H264, gpuAccelerationEnabled: true, preferredHardwareAccel: "QuickSync",
            availableEncoders: new[] { HardwareEncoderKind.NvencH264 });

        result.Should().BeNull();
    }
}
