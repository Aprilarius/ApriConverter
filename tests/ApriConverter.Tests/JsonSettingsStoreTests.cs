using ApriConverter.Core;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class JsonSettingsStoreTests : IDisposable
{
    private readonly string _tempFile = Path.Combine(Path.GetTempPath(), $"apriconverter-test-{Guid.NewGuid()}.json");

    [Fact]
    public void Load_MissingFile_ReturnsDefaultSettings()
    {
        var store = new JsonSettingsStore(_tempFile);

        var settings = store.Load();

        settings.Theme.Should().Be("Light");
        settings.Language.Should().Be("ru");
    }

    [Fact]
    public void SaveThenLoad_RoundTripsAllFields()
    {
        var store = new JsonSettingsStore(_tempFile);
        var original = new AppSettings
        {
            Theme = "Dark",
            Language = "en",
            DefaultOutputFolder = "C:\\Output",
            FFmpegPath = "C:\\tools\\ffmpeg.exe",
            FFprobePath = "C:\\tools\\ffprobe.exe",
            LastPresetName = "YouTube 1080p",
            PreferredHardwareAccel = "Nvenc",
            MaxCpuThreads = 4,
            ProcessPriority = "AboveNormal",
            MaxSimultaneousGpuJobs = 2
        };

        store.Save(original);
        var loaded = store.Load();

        loaded.Should().BeEquivalentTo(original);
    }

    [Fact]
    public void Load_CorruptJson_ReturnsDefaultSettingsInsteadOfThrowing()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_tempFile)!);
        File.WriteAllText(_tempFile, "{ not valid json");
        var store = new JsonSettingsStore(_tempFile);

        var settings = store.Load();

        settings.Should().BeEquivalentTo(new AppSettings());
    }

    public void Dispose()
    {
        if (File.Exists(_tempFile)) File.Delete(_tempFile);
    }
}
