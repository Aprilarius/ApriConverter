using System.Globalization;
using ApriConverter.Core.Models;

namespace ApriConverter.FFmpeg;

public static class FFmpegArgumentBuilder
{
    public static IReadOnlyList<string> Build(string inputFilePath, EncodingSettings encoding, string outputFilePath)
    {
        var args = new List<string> { "-y", "-i", inputFilePath };

        if (encoding.Width is int w && encoding.Height is int h)
        {
            args.Add("-vf");
            args.Add($"scale={w}:{h}");
        }

        args.Add("-c:v");
        args.Add(encoding.HardwareAccel is HardwareEncoderKind hw ? HardwareEncoderNames.For(hw) : MapVideoCodec(encoding.VideoCodec));

        if (encoding.VideoCodec != VideoCodec.Copy)
        {
            args.Add("-b:v");
            args.Add($"{encoding.VideoBitrateKbps}k");
        }

        if (encoding.Fps is double fps)
        {
            args.Add("-r");
            args.Add(fps.ToString(CultureInfo.InvariantCulture));
        }

        if (encoding.MaxThreads is int maxThreads)
        {
            args.Add("-threads");
            args.Add(maxThreads.ToString(CultureInfo.InvariantCulture));
        }

        args.Add("-c:a");
        args.Add(MapAudioCodec(encoding.AudioCodec));

        if (encoding.AudioCodec != AudioCodec.Copy)
        {
            args.Add("-b:a");
            args.Add($"{encoding.AudioBitrateKbps}k");
        }

        args.Add(outputFilePath);
        return args;
    }

    private static string MapVideoCodec(VideoCodec codec) => codec switch
    {
        VideoCodec.H264 => "libx264",
        VideoCodec.H265 => "libx265",
        VideoCodec.Vp9 => "libvpx-vp9",
        VideoCodec.Av1 => "libaom-av1",
        VideoCodec.Copy => "copy",
        _ => throw new ArgumentOutOfRangeException(nameof(codec))
    };

    private static string MapAudioCodec(AudioCodec codec) => codec switch
    {
        AudioCodec.Aac => "aac",
        AudioCodec.Mp3 => "libmp3lame",
        AudioCodec.Opus => "libopus",
        AudioCodec.Copy => "copy",
        _ => throw new ArgumentOutOfRangeException(nameof(codec))
    };
}
