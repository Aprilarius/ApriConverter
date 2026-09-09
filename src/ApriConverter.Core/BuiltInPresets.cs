using ApriConverter.Core.Models;

namespace ApriConverter.Core;

public static class BuiltInPresets
{
    public static IReadOnlyList<Preset> All { get; } = new[]
    {
        new Preset
        {
            Name = "YouTube 1080p",
            Category = PresetCategory.Social,
            Description = "H.264, 1920×1080, 8000 кбит/с видео, AAC 192 кбит/с",
            Settings = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H264,
                AudioCodec = AudioCodec.Aac,
                Width = 1920,
                Height = 1080,
                VideoBitrateKbps = 8000,
                AudioBitrateKbps = 192,
                Fps = null
            }
        },
        new Preset
        {
            Name = "WhatsApp",
            Category = PresetCategory.Social,
            Description = "H.264, 848×480, 1000 кбит/с видео, AAC 128 кбит/с — под лимит размера мессенджера",
            Settings = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H264,
                AudioCodec = AudioCodec.Aac,
                Width = 848,
                Height = 480,
                VideoBitrateKbps = 1000,
                AudioBitrateKbps = 128,
                Fps = 30
            }
        },
        new Preset
        {
            Name = "Instagram Reels",
            Category = PresetCategory.Social,
            Description = "H.264, 1080×1920 (вертикальное), 5000 кбит/с видео, AAC 128 кбит/с",
            Settings = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H264,
                AudioCodec = AudioCodec.Aac,
                Width = 1080,
                Height = 1920,
                VideoBitrateKbps = 5000,
                AudioBitrateKbps = 128,
                Fps = 30
            }
        },
        new Preset
        {
            Name = "Минимальный размер",
            Category = PresetCategory.Quality,
            Description = "H.265, исходное разрешение, 800 кбит/с видео, AAC 96 кбит/с",
            Settings = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H265,
                AudioCodec = AudioCodec.Aac,
                Width = null,
                Height = null,
                VideoBitrateKbps = 800,
                AudioBitrateKbps = 96,
                Fps = null
            }
        },
        new Preset
        {
            Name = "Максимальное качество",
            Category = PresetCategory.Quality,
            Description = "H.264, исходное разрешение, 20000 кбит/с видео, AAC 320 кбит/с",
            Settings = new EncodingSettings
            {
                Container = ContainerFormat.Mkv,
                VideoCodec = VideoCodec.H264,
                AudioCodec = AudioCodec.Aac,
                Width = null,
                Height = null,
                VideoBitrateKbps = 20000,
                AudioBitrateKbps = 320,
                Fps = null
            }
        },
        new Preset
        {
            Name = "iPhone",
            Category = PresetCategory.Device,
            Description = "H.265, исходное разрешение, 6000 кбит/с видео, AAC 128 кбит/с",
            Settings = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H265,
                AudioCodec = AudioCodec.Aac,
                Width = null,
                Height = null,
                VideoBitrateKbps = 6000,
                AudioBitrateKbps = 128,
                Fps = null
            }
        },
        new Preset
        {
            Name = "Android",
            Category = PresetCategory.Device,
            Description = "H.264, исходное разрешение, 6000 кбит/с видео, AAC 128 кбит/с — широкая совместимость",
            Settings = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H264,
                AudioCodec = AudioCodec.Aac,
                Width = null,
                Height = null,
                VideoBitrateKbps = 6000,
                AudioBitrateKbps = 128,
                Fps = null
            }
        },
        new Preset
        {
            Name = "PlayStation 5",
            Category = PresetCategory.Device,
            Description = "H.264, 1920×1080, 10000 кбит/с видео, AAC 192 кбит/с",
            Settings = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H264,
                AudioCodec = AudioCodec.Aac,
                Width = 1920,
                Height = 1080,
                VideoBitrateKbps = 10000,
                AudioBitrateKbps = 192,
                Fps = null
            }
        },
        new Preset
        {
            Name = "Xbox",
            Category = PresetCategory.Device,
            Description = "H.264, 1920×1080, 10000 кбит/с видео, AAC 192 кбит/с",
            Settings = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H264,
                AudioCodec = AudioCodec.Aac,
                Width = 1920,
                Height = 1080,
                VideoBitrateKbps = 10000,
                AudioBitrateKbps = 192,
                Fps = null
            }
        },
        new Preset
        {
            Name = "TikTok",
            Category = PresetCategory.Social,
            Description = "H.264, 1080×1920 (вертикальное), 5000 кбит/с видео, AAC 128 кбит/с",
            Settings = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H264,
                AudioCodec = AudioCodec.Aac,
                Width = 1080,
                Height = 1920,
                VideoBitrateKbps = 5000,
                AudioBitrateKbps = 128,
                Fps = 30
            }
        },
        new Preset
        {
            Name = "X (Twitter)",
            Category = PresetCategory.Social,
            Description = "H.264, 1280×720, 5000 кбит/с видео, AAC 128 кбит/с",
            Settings = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H264,
                AudioCodec = AudioCodec.Aac,
                Width = 1280,
                Height = 720,
                VideoBitrateKbps = 5000,
                AudioBitrateKbps = 128,
                Fps = null
            }
        },
        new Preset
        {
            Name = "LinkedIn",
            Category = PresetCategory.Social,
            Description = "H.264, 1920×1080, 5000 кбит/с видео, AAC 128 кбит/с",
            Settings = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H264,
                AudioCodec = AudioCodec.Aac,
                Width = 1920,
                Height = 1080,
                VideoBitrateKbps = 5000,
                AudioBitrateKbps = 128,
                Fps = null
            }
        }
    };
}
