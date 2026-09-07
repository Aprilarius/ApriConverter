namespace ApriConverter.Core.Models;

public enum HardwareEncoderKind { NvencH264, NvencHevc, QsvH264, QsvHevc, AmfH264, AmfHevc }

public static class HardwareEncoderNames
{
    public static string For(HardwareEncoderKind kind) => kind switch
    {
        HardwareEncoderKind.NvencH264 => "h264_nvenc",
        HardwareEncoderKind.NvencHevc => "hevc_nvenc",
        HardwareEncoderKind.QsvH264 => "h264_qsv",
        HardwareEncoderKind.QsvHevc => "hevc_qsv",
        HardwareEncoderKind.AmfH264 => "h264_amf",
        HardwareEncoderKind.AmfHevc => "hevc_amf",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static IReadOnlyList<HardwareEncoderKind> All { get; } =
        (HardwareEncoderKind[])Enum.GetValues(typeof(HardwareEncoderKind));
}
