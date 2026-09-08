# Phase 5 (Compression Section) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a standalone "Сжатие" (Compression) section to the sidebar, with its own file queue, that lets the user compress a video (bitrate or target-size, format/codec auto-derived from the source) completely independent of the existing "Convert" flow.

**Architecture:** Extract an `IJobDefaultsSource` interface out of `QueueViewModel`'s current hard dependency on `OutputSettingsViewModel`, so a queue's per-file `EncodingSettings` can come from either a global user-chosen format (Convert, unchanged behavior) or a per-file source-derived format (the new Compression queue). A new `CompressionSettingsViewModel` implements the interface, mapping each file's own container/codec via a new `SourceFormatMapper` (Core). A second `QueueViewModel` instance (distinct DI type `CompressQueueViewModel`, a marker subclass — the container can't otherwise register two singletons of the same concrete type) drives the new section, reusing 100% of the existing queue/concurrency/GPU/pause/resume/hardware-fallback machinery. Both queues feed the same `HistoryViewModel`.

**Tech Stack:** C#/.NET 8, WPF, CommunityToolkit.Mvvm, Microsoft.Extensions.DependencyInjection (constructor injection, no keyed services), xUnit + FluentAssertions.

**Spec:** docs/superpowers/specs/2026-09-08-phase5-compression-section-design.md

## Global Constraints

- Compression section has NO container/codec/resolution/FPS pickers — output format is always derived from the source file (§3.2/3.4 of the spec).
- Compression section has NO editing tools (trim/speed/crop/watermark/filters) — pure compression only (§2.1).
- Bitrate slider range: 500–25000 kbps, step 100. Target-size range: 1–2000 MB, step 1. (Same ranges already used elsewhere in the app — stay consistent.)
- `HardwareAccel` for Compression jobs is recomputed **per file** inside `BuildEncodingSettings` (not cached once like `OutputSettingsViewModel.HardwareAccel`) — the source codec varies per file (spec §3.3).
- Both Convert's and Compression's completed jobs land in the same `HistoryViewModel.Entries` — no per-source distinction required.
- Every existing test must keep passing unmodified unless a task's own brief says otherwise — `OutputSettingsViewModel`'s public API/behavior does not change from Convert's point of view.

---

### Task 1: `SourceFormatMapper` (Core)

**Files:**
- Create: `src/ApriConverter.Core/SourceFormatMapper.cs`
- Test: `tests/ApriConverter.Tests/SourceFormatMapperTests.cs`

**Interfaces:**
- Produces: `ApriConverter.Core.SourceFormatMapper` with three static methods:
  - `ContainerFormat MapContainer(string filePath)`
  - `VideoCodec MapVideoCodec(string videoCodecName)`
  - `AudioCodec MapAudioCodec(string? audioCodecName)`
  (All in namespace `ApriConverter.Core`, using `ApriConverter.Core.Models` for the enums — same pattern as `SizeEstimator`.)

- [ ] **Step 1: Write the failing tests**

```csharp
using ApriConverter.Core;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class SourceFormatMapperTests
{
    [Theory]
    [InlineData("C:\\video.mp4", ContainerFormat.Mp4)]
    [InlineData("C:\\video.MP4", ContainerFormat.Mp4)]
    [InlineData("C:\\video.mkv", ContainerFormat.Mkv)]
    [InlineData("C:\\video.avi", ContainerFormat.Avi)]
    [InlineData("C:\\video.mov", ContainerFormat.Mov)]
    [InlineData("C:\\video.webm", ContainerFormat.WebM)]
    [InlineData("C:\\video.flv", ContainerFormat.Flv)]
    [InlineData("C:\\video.wmv", ContainerFormat.Wmv)]
    [InlineData("C:\\video.exoticext", ContainerFormat.Mp4)]
    [InlineData("C:\\noextension", ContainerFormat.Mp4)]
    public void MapContainer_ReturnsExpectedFormat(string filePath, ContainerFormat expected)
    {
        SourceFormatMapper.MapContainer(filePath).Should().Be(expected);
    }

    [Theory]
    [InlineData("h264", VideoCodec.H264)]
    [InlineData("H264", VideoCodec.H264)]
    [InlineData("hevc", VideoCodec.H265)]
    [InlineData("h265", VideoCodec.H265)]
    [InlineData("vp9", VideoCodec.Vp9)]
    [InlineData("av1", VideoCodec.Av1)]
    [InlineData("mpeg4", VideoCodec.H264)]
    [InlineData("", VideoCodec.H264)]
    public void MapVideoCodec_ReturnsExpectedCodec(string videoCodecName, VideoCodec expected)
    {
        SourceFormatMapper.MapVideoCodec(videoCodecName).Should().Be(expected);
    }

    [Theory]
    [InlineData("aac", AudioCodec.Aac)]
    [InlineData("AAC", AudioCodec.Aac)]
    [InlineData("mp3", AudioCodec.Mp3)]
    [InlineData("opus", AudioCodec.Opus)]
    [InlineData("flac", AudioCodec.Aac)]
    [InlineData(null, AudioCodec.Aac)]
    [InlineData("", AudioCodec.Aac)]
    public void MapAudioCodec_ReturnsExpectedCodec(string? audioCodecName, AudioCodec expected)
    {
        SourceFormatMapper.MapAudioCodec(audioCodecName).Should().Be(expected);
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test --filter "FullyQualifiedName~SourceFormatMapperTests"`
Expected: compile error — `SourceFormatMapper` does not exist.

- [ ] **Step 3: Write the implementation**

```csharp
using ApriConverter.Core.Models;

namespace ApriConverter.Core;

/// <summary>Derives output format/codec choices from a SOURCE file — used by the Compression
/// section, which has no format/codec picker of its own (output stays in the same container
/// and video/audio codec family as the input; only bitrate changes).</summary>
public static class SourceFormatMapper
{
    public static ContainerFormat MapContainer(string filePath)
    {
        var extension = Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant();
        return extension switch
        {
            "MP4" => ContainerFormat.Mp4,
            "MKV" => ContainerFormat.Mkv,
            "AVI" => ContainerFormat.Avi,
            "MOV" => ContainerFormat.Mov,
            "WEBM" => ContainerFormat.WebM,
            "FLV" => ContainerFormat.Flv,
            "WMV" => ContainerFormat.Wmv,
            _ => ContainerFormat.Mp4
        };
    }

    public static VideoCodec MapVideoCodec(string videoCodecName) => videoCodecName.ToUpperInvariant() switch
    {
        "H264" => VideoCodec.H264,
        "HEVC" or "H265" => VideoCodec.H265,
        "VP9" => VideoCodec.Vp9,
        "AV1" => VideoCodec.Av1,
        _ => VideoCodec.H264
    };

    public static AudioCodec MapAudioCodec(string? audioCodecName) => audioCodecName?.ToUpperInvariant() switch
    {
        "AAC" => AudioCodec.Aac,
        "MP3" => AudioCodec.Mp3,
        "OPUS" => AudioCodec.Opus,
        _ => AudioCodec.Aac
    };
}
```

Note: `using System.IO;` if not already implicitly available — this project has `ImplicitUsings` enabled (`Microsoft.NET.Sdk`), so `Path`/`System.IO` are available without an explicit `using`, matching the rest of `ApriConverter.Core`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test --filter "FullyQualifiedName~SourceFormatMapperTests"`
Expected: PASS, all cases green.

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.Core/SourceFormatMapper.cs tests/ApriConverter.Tests/SourceFormatMapperTests.cs
git commit -m "feat(core): add SourceFormatMapper for source-derived output format"
```

---

### Task 2: `IJobDefaultsSource` — decouple `QueueViewModel` from `OutputSettingsViewModel`

**Files:**
- Create: `src/ApriConverter.App/Abstractions/IJobDefaultsSource.cs`
- Modify: `src/ApriConverter.App/ViewModels/OutputSettingsViewModel.cs`
- Modify: `src/ApriConverter.App/ViewModels/QueueViewModel.cs`
- Test: `tests/ApriConverter.Tests/QueueViewModelTests.cs` (no behavior changes expected — existing tests must keep passing as-is; this task's own test additions go here too)

**Interfaces:**
- Consumes: `ApriConverter.Core.Models.MediaFile`, `ApriConverter.Core.Models.EncodingSettings` (both already exist).
- Produces:
  - `ApriConverter.App.Abstractions.IJobDefaultsSource` — `string OutputFolder { get; }`, `void OnFileProbed(MediaFile mediaFile)`, `EncodingSettings BuildEncodingSettings(MediaFile mediaFile)`.
  - `OutputSettingsViewModel` now implements `IJobDefaultsSource`.
  - `QueueViewModel`'s constructor parameter type changes from `OutputSettingsViewModel outputSettings` to `IJobDefaultsSource jobDefaults` (same parameter position, same field name pattern — rename the private field from `_outputSettings` to `_jobDefaults`).

- [ ] **Step 1: Add the interface**

```csharp
using ApriConverter.Core.Models;

namespace ApriConverter.App.Abstractions;

/// <summary>What a QueueViewModel needs to build a new job's EncodingSettings and know where to
/// save it — implemented by OutputSettingsViewModel (Convert: one global user-chosen format for
/// every file) and CompressionSettingsViewModel (Compression: format derived per-file from each
/// file's own source, only bitrate is shared/user-chosen).</summary>
public interface IJobDefaultsSource
{
    string OutputFolder { get; }

    /// <summary>Called right after a file is probed — OutputSettingsViewModel uses this to
    /// update its live size-estimate (SourceDuration); CompressionSettingsViewModel does the
    /// same for its own estimate.</summary>
    void OnFileProbed(MediaFile mediaFile);

    /// <summary>Builds the EncodingSettings for this specific file. Called once when the file is
    /// added, and again right before the job starts running (QueueViewModel.RunJobAsync
    /// re-materializes format/bitrate from "live" settings in case they changed after the file
    /// was queued but before it started) — always passed that job's OWN MediaFile, so a
    /// per-file-derived implementation (Compression) never picks up a different file's format.</summary>
    EncodingSettings BuildEncodingSettings(MediaFile mediaFile);
}
```

- [ ] **Step 2: Make `OutputSettingsViewModel` implement it**

In `src/ApriConverter.App/ViewModels/OutputSettingsViewModel.cs`:

Add `using ApriConverter.App.Abstractions;` to the usings, and change the class declaration:

```csharp
public partial class OutputSettingsViewModel : ObservableObject, IJobDefaultsSource
```

Add these two methods anywhere in the class body (e.g. right after `ToEncodingSettings()`):

```csharp
public void OnFileProbed(MediaFile mediaFile) => SourceDuration = mediaFile.Duration;

public EncodingSettings BuildEncodingSettings(MediaFile mediaFile) => ToEncodingSettings();
```

Do NOT remove or change `ToEncodingSettings()` itself — it stays exactly as-is (still used directly by anything that already calls it, if anything does outside QueueViewModel; grep to confirm before deleting call sites — do not delete it regardless, this task only ADDS the interface implementation).

- [ ] **Step 3: Verify build after Step 2**

Run: `dotnet build`
Expected: 0 errors (OutputSettingsViewModel now implements the interface but nothing consumes it as the interface type yet).

- [ ] **Step 4: Retrofit `QueueViewModel` to depend on the interface**

In `src/ApriConverter.App/ViewModels/QueueViewModel.cs`:

Add `using ApriConverter.App.Abstractions;` to the usings.

Change the field declaration:
```csharp
private readonly IJobDefaultsSource _jobDefaults;
```
(was `private readonly OutputSettingsViewModel _outputSettings;`)

Change the constructor parameter type and the two assignment/usage sites — the constructor signature becomes:
```csharp
public QueueViewModel(IMediaProbe mediaProbe, IConversionEngine engine, IJobDefaultsSource jobDefaults, ILogger<QueueViewModel>? logger = null,
    ISettingsStore? settingsStore = null, Action<string>? notifyBatchFinished = null)
{
    _mediaProbe = mediaProbe;
    _engine = engine;
    _jobDefaults = jobDefaults;
    _logger = logger ?? NullLogger<QueueViewModel>.Instance;
    _settingsStore = settingsStore;
    _notifyBatchFinished = notifyBatchFinished ?? (_ => { });
    Items.CollectionChanged += (_, _) => HasItems = Items.Count > 0;
}
```
(Keep the existing XML doc comment on the constructor — just update the parameter list it describes.)

In `AddFileAsync`, replace:
```csharp
var mediaFile = await _mediaProbe.ProbeAsync(filePath);
_outputSettings.SourceDuration = mediaFile.Duration;
var job = new ConversionJob
{
    Source = mediaFile,
    Encoding = _outputSettings.ToEncodingSettings(),
    OutputFilePath = BuildOutputPath(mediaFile)
};
```
with:
```csharp
var mediaFile = await _mediaProbe.ProbeAsync(filePath);
_jobDefaults.OnFileProbed(mediaFile);
var job = new ConversionJob
{
    Source = mediaFile,
    Encoding = _jobDefaults.BuildEncodingSettings(mediaFile),
    OutputFilePath = BuildOutputPath(mediaFile)
};
```

In `RunJobAsync`, replace:
```csharp
var liveSettings = _outputSettings.ToEncodingSettings();
job.Encoding = job.Encoding with
{
    Container = liveSettings.Container,
    VideoCodec = liveSettings.VideoCodec,
    AudioCodec = liveSettings.AudioCodec,
    Width = liveSettings.Width,
    Height = liveSettings.Height,
    VideoBitrateKbps = liveSettings.VideoBitrateKbps,
    AudioBitrateKbps = liveSettings.AudioBitrateKbps,
    Fps = liveSettings.Fps
};
```
with:
```csharp
var liveSettings = _jobDefaults.BuildEncodingSettings(job.Source);
job.Encoding = job.Encoding with
{
    Container = liveSettings.Container,
    VideoCodec = liveSettings.VideoCodec,
    AudioCodec = liveSettings.AudioCodec,
    Width = liveSettings.Width,
    Height = liveSettings.Height,
    VideoBitrateKbps = liveSettings.VideoBitrateKbps,
    AudioBitrateKbps = liveSettings.AudioBitrateKbps,
    Fps = liveSettings.Fps
};
```
(Only the right-hand side of the first line changes — `job.Source` is that job's own probed `MediaFile`, already stored on the `ConversionJob`. The comment block above this code in the current file, explaining why `HardwareAccel`/`MaxThreads`/`ProcessPriority` are deliberately excluded from this resync, stays unchanged and still applies.)

In `BuildOutputPath`, replace the one remaining reference:
```csharp
private string BuildOutputPath(MediaFile source)
{
    var fileName = Path.GetFileNameWithoutExtension(source.FilePath);
    var extension = _outputSettings.Container switch
```
The `_outputSettings.Container` reference no longer compiles (the interface has no `Container` property — Convert and Compression both need the extension to come from whatever `EncodingSettings` was actually built for this job, not a separately-tracked global). Change `BuildOutputPath` to take the resolved `EncodingSettings` instead of deriving the extension from `_jobDefaults` directly:

```csharp
private string BuildOutputPath(MediaFile source, EncodingSettings encoding)
{
    var fileName = Path.GetFileNameWithoutExtension(source.FilePath);
    var extension = encoding.Container switch
    {
        ContainerFormat.Mp4 => ".mp4",
        ContainerFormat.Mkv => ".mkv",
        ContainerFormat.Avi => ".avi",
        ContainerFormat.Mov => ".mov",
        ContainerFormat.WebM => ".webm",
        ContainerFormat.Flv => ".flv",
        ContainerFormat.Wmv => ".wmv",
        _ => ".mp4"
    };
    return Path.Combine(_jobDefaults.OutputFolder, $"{fileName}_converted{extension}");
}
```

This changes both call sites. In `AddFileAsync`, `BuildOutputPath` is called with only `mediaFile` today; since `Encoding` is built in the same block, reorder so `Encoding` exists first:
```csharp
var mediaFile = await _mediaProbe.ProbeAsync(filePath);
_jobDefaults.OnFileProbed(mediaFile);
var encoding = _jobDefaults.BuildEncodingSettings(mediaFile);
var job = new ConversionJob
{
    Source = mediaFile,
    Encoding = encoding,
    OutputFilePath = BuildOutputPath(mediaFile, encoding)
};
```
In `RunJobAsync`, the existing line `job.OutputFilePath = BuildOutputPath(job.Source);` becomes `job.OutputFilePath = BuildOutputPath(job.Source, job.Encoding);` (placed after the `job.Encoding = job.Encoding with { ... }` reassignment above it, so it uses the freshly-resynced encoding's container — same relative ordering as today, just passing the extra argument).

- [ ] **Step 5: Run the full existing test suite to confirm nothing broke**

Run: `dotnet test`
Expected: same pass count as before this task (this is a pure refactor — every existing `QueueViewModelTests`/`OutputSettingsViewModelTests`/`HistoryViewModelTests` test constructs `QueueViewModel` with a concrete `OutputSettingsViewModel`, which now satisfies the `IJobDefaultsSource` parameter type transparently — no test file changes should be needed for this to keep compiling and passing).

- [ ] **Step 6: Add a regression test proving per-file format resync**

This is the concrete correctness property described in spec §3.2 — add it to `tests/ApriConverter.Tests/QueueViewModelTests.cs` (near the other `SetJobEncoding`/`AddFileAsync` tests):

```csharp
file sealed class PerFileFormatJobDefaultsSource : IJobDefaultsSource
{
    public string OutputFolder { get; init; } = "C:\\Output";
    public void OnFileProbed(MediaFile mediaFile) { }

    public EncodingSettings BuildEncodingSettings(MediaFile mediaFile) => new()
    {
        Container = SourceFormatMapper.MapContainer(mediaFile.FilePath),
        VideoCodec = SourceFormatMapper.MapVideoCodec(mediaFile.VideoCodecName),
        AudioCodec = SourceFormatMapper.MapAudioCodec(mediaFile.AudioCodecName),
        VideoBitrateKbps = 4000,
        AudioBitrateKbps = 128
    };
}

file sealed class MultiFormatFakeMediaProbe : IMediaProbe
{
    public Task<MediaFile> ProbeAsync(string filePath, CancellationToken cancellationToken = default) =>
        Task.FromResult(new MediaFile
        {
            FilePath = filePath,
            Duration = TimeSpan.FromSeconds(10),
            Width = 1920, Height = 1080,
            VideoCodecName = filePath.EndsWith(".webm") ? "vp9" : "h264",
            BitrateBps = 4_000_000,
            FileSizeBytes = 10_000_000
        });
}
```

Add these two `file sealed class` helpers near the top of `QueueViewModelTests.cs` alongside the other `file sealed class` fakes already there, then add the test itself near `SetJobEncoding_ExistingJob_UpdatesJobEncoding`:

```csharp
[Fact]
public async Task AddFileAsync_TwoFilesWithDifferentSourceFormats_EachJobKeepsItsOwnFormat()
{
    var jobDefaults = new PerFileFormatJobDefaultsSource();
    var vm = new QueueViewModel(new MultiFormatFakeMediaProbe(), new FakeConversionEngine(), jobDefaults);

    await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
    await vm.AddFileCommand.ExecuteAsync("C:\\b.webm");

    vm.GetJob(vm.Items[0].JobId)!.Encoding.Container.Should().Be(ContainerFormat.Mp4);
    vm.GetJob(vm.Items[0].JobId)!.Encoding.VideoCodec.Should().Be(VideoCodec.H264);
    vm.GetJob(vm.Items[1].JobId)!.Encoding.Container.Should().Be(ContainerFormat.WebM);
    vm.GetJob(vm.Items[1].JobId)!.Encoding.VideoCodec.Should().Be(VideoCodec.Vp9);
}

[Fact]
public async Task RunJobAsync_ResyncsEncodingFromThisJobsOwnSourceNotAnotherJobs()
{
    var jobDefaults = new PerFileFormatJobDefaultsSource();
    var vm = new QueueViewModel(new MultiFormatFakeMediaProbe(), new FakeConversionEngine(), jobDefaults);
    await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
    await vm.AddFileCommand.ExecuteAsync("C:\\b.webm");

    await vm.StartQueueCommand.ExecuteAsync(null);
    await WaitForTerminalStatusAsync(vm.Items[0]);
    await WaitForTerminalStatusAsync(vm.Items[1]);

    vm.GetJob(vm.Items[0].JobId)!.Encoding.Container.Should().Be(ContainerFormat.Mp4);
    vm.GetJob(vm.Items[1].JobId)!.Encoding.Container.Should().Be(ContainerFormat.WebM);
}
```

Add `using ApriConverter.App.Abstractions;` and `using ApriConverter.Core;` to the top of `QueueViewModelTests.cs` if not already present (check first — `ApriConverter.Core` is likely already imported for `SizeEstimator`/`BuiltInPresets` elsewhere in that file).

- [ ] **Step 7: Run the new tests**

Run: `dotnet test --filter "FullyQualifiedName~AddFileAsync_TwoFilesWithDifferentSourceFormats|FullyQualifiedName~RunJobAsync_ResyncsEncodingFromThisJobsOwnSource"`
Expected: PASS.

- [ ] **Step 8: Run the full suite one more time**

Run: `dotnet test`
Expected: previous total + 2, all passing, 0 failed.

- [ ] **Step 9: Commit**

```bash
git add src/ApriConverter.App/Abstractions/IJobDefaultsSource.cs src/ApriConverter.App/ViewModels/OutputSettingsViewModel.cs src/ApriConverter.App/ViewModels/QueueViewModel.cs tests/ApriConverter.Tests/QueueViewModelTests.cs
git commit -m "refactor(app): extract IJobDefaultsSource so QueueViewModel no longer hard-depends on OutputSettingsViewModel"
```

---

### Task 3: `CompressionSettingsViewModel`

**Files:**
- Create: `src/ApriConverter.App/ViewModels/CompressionSettingsViewModel.cs`
- Test: `tests/ApriConverter.Tests/CompressionSettingsViewModelTests.cs`

**Interfaces:**
- Consumes: `IJobDefaultsSource` (Task 2), `SourceFormatMapper` (Task 1), `HardwareAccelSelector.Select(VideoCodec, bool, string, IReadOnlyList<HardwareEncoderKind>)` (already exists in `ApriConverter.Core`), `SizeEstimator.EstimateBytes`/`CalculateBitrateForTargetSize` (already exists), `HardwareCapabilities` and `ISettingsStore` (already exist — same two dependencies `OutputSettingsViewModel` takes).
- Produces: `CompressionSettingsViewModel` — public settable `VideoBitrateKbps`/`AudioBitrateKbps`/`TargetSizeMode`/`TargetSizeMb`/`OutputFolder`/`MaxThreads`/`ProcessPriority`, read-only `EstimatedSizeBytes`, method `RefreshFromSettings()`. Implements `IJobDefaultsSource`.

- [ ] **Step 1: Write the failing tests**

```csharp
using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FakeSettingsStoreForCompressionTests : ISettingsStore
{
    public AppSettings CurrentSettings { get; set; } = new();
    public AppSettings Load() => CurrentSettings;
    public void Save(AppSettings settings) => CurrentSettings = settings;
}

public class CompressionSettingsViewModelTests
{
    private static MediaFile MakeMediaFile(string filePath = "C:\\video.mp4", string videoCodecName = "h264", string? audioCodecName = "aac") => new()
    {
        FilePath = filePath, Duration = TimeSpan.FromSeconds(60), Width = 1920, Height = 1080,
        VideoCodecName = videoCodecName, AudioCodecName = audioCodecName, BitrateBps = 4_000_000, FileSizeBytes = 10_000_000
    };

    [Fact]
    public void BuildEncodingSettings_DerivesContainerAndCodecsFromSourceFile()
    {
        var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests());
        var mediaFile = MakeMediaFile(filePath: "C:\\video.webm", videoCodecName: "vp9", audioCodecName: "opus");

        var settings = vm.BuildEncodingSettings(mediaFile);

        settings.Container.Should().Be(ContainerFormat.WebM);
        settings.VideoCodec.Should().Be(VideoCodec.Vp9);
        settings.AudioCodec.Should().Be(AudioCodec.Opus);
    }

    [Fact]
    public void BuildEncodingSettings_UsesConfiguredBitrates()
    {
        var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests())
        {
            VideoBitrateKbps = 6000,
            AudioBitrateKbps = 192
        };

        var settings = vm.BuildEncodingSettings(MakeMediaFile());

        settings.VideoBitrateKbps.Should().Be(6000);
        settings.AudioBitrateKbps.Should().Be(192);
    }

    [Fact]
    public void BuildEncodingSettings_LeavesWidthHeightFpsNull_PreservingSourceResolution()
    {
        var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests());

        var settings = vm.BuildEncodingSettings(MakeMediaFile());

        settings.Width.Should().BeNull();
        settings.Height.Should().BeNull();
        settings.Fps.Should().BeNull();
    }

    [Fact]
    public void OnFileProbed_UpdatesEstimateUsingThatFilesDuration()
    {
        var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests())
        {
            VideoBitrateKbps = 4000,
            AudioBitrateKbps = 128
        };

        vm.OnFileProbed(MakeMediaFile());

        vm.EstimatedSizeBytes.Should().Be(SizeEstimator.EstimateBytes(TimeSpan.FromSeconds(60), 4000, 128));
    }

    [Fact]
    public void TargetSizeMode_On_ComputesVideoBitrateFromTargetSize()
    {
        var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests())
        {
            AudioBitrateKbps = 128
        };
        vm.OnFileProbed(MakeMediaFile());

        vm.TargetSizeMode = true;
        vm.TargetSizeMb = 10;

        vm.VideoBitrateKbps.Should().Be(SizeEstimator.CalculateBitrateForTargetSize(TimeSpan.FromSeconds(60), 10L * 1024 * 1024, 128));
        vm.EstimatedSizeBytes.Should().Be(10L * 1024 * 1024);
    }

    [Fact]
    public void BuildEncodingSettings_HardwareAccelRecalculatedPerFile_DifferentCodecsGetIndependentSelection()
    {
        var capabilities = new HardwareCapabilities();
        typeof(HardwareCapabilities).GetProperty(nameof(HardwareCapabilities.AvailableEncoders))!
            .SetValue(capabilities, new[] { HardwareEncoderKind.NvencH264 });
        var settingsStore = new FakeSettingsStoreForCompressionTests { CurrentSettings = new AppSettings { GpuAcceleration = true, PreferredHardwareAccel = "Auto" } };
        var vm = new CompressionSettingsViewModel(capabilities, settingsStore);

        var h264Settings = vm.BuildEncodingSettings(MakeMediaFile(videoCodecName: "h264"));
        var vp9Settings = vm.BuildEncodingSettings(MakeMediaFile(filePath: "C:\\video.webm", videoCodecName: "vp9"));

        h264Settings.HardwareAccel.Should().Be(HardwareEncoderKind.NvencH264);
        vp9Settings.HardwareAccel.Should().BeNull("HardwareAccelSelector only supports H264/H265, and only NVENC-H264 is available here");
    }

    [Fact]
    public void RefreshFromSettings_ReadsMaxThreadsAndProcessPriorityFromStore()
    {
        var settingsStore = new FakeSettingsStoreForCompressionTests { CurrentSettings = new AppSettings { MaxCpuThreads = 4, ProcessPriority = "AboveNormal" } };
        var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), settingsStore);

        vm.RefreshFromSettings();

        vm.MaxThreads.Should().Be(4);
        vm.ProcessPriority.Should().Be(System.Diagnostics.ProcessPriorityClass.AboveNormal);
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test --filter "FullyQualifiedName~CompressionSettingsViewModelTests"`
Expected: compile error — `CompressionSettingsViewModel` does not exist.

- [ ] **Step 3: Write the implementation**

```csharp
using ApriConverter.App.Abstractions;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Win32;

namespace ApriConverter.App.ViewModels;

/// <summary>Drives the Compression section's settings — unlike OutputSettingsViewModel, there is
/// no user-facing container/codec/resolution choice: BuildEncodingSettings derives those from
/// each file's own source via SourceFormatMapper. Only bitrate/target-size (and the usual
/// hardware/thread/priority knobs) are shared across every file in this queue.</summary>
public partial class CompressionSettingsViewModel : ObservableObject, IJobDefaultsSource
{
    private readonly HardwareCapabilities _hardwareCapabilities;
    private readonly ISettingsStore _settingsStore;
    private bool _isRecalculating;

    [ObservableProperty] private int _videoBitrateKbps = 4000;
    [ObservableProperty] private int _audioBitrateKbps = 128;
    [ObservableProperty] private bool _targetSizeMode;
    [ObservableProperty] private int _targetSizeMb = 25;
    [ObservableProperty] private long _estimatedSizeBytes;
    [ObservableProperty] private TimeSpan _lastProbedDuration;
    [ObservableProperty] private string _outputFolder = string.Empty;
    [ObservableProperty] private int? _maxThreads;
    [ObservableProperty] private System.Diagnostics.ProcessPriorityClass _processPriority = System.Diagnostics.ProcessPriorityClass.Normal;

    public CompressionSettingsViewModel(HardwareCapabilities hardwareCapabilities, ISettingsStore settingsStore)
    {
        _hardwareCapabilities = hardwareCapabilities;
        _settingsStore = settingsStore;
    }

    partial void OnVideoBitrateKbpsChanged(int value) => RecalculateEstimate();
    partial void OnAudioBitrateKbpsChanged(int value) => RecalculateEstimate();
    partial void OnTargetSizeModeChanged(bool value) => RecalculateEstimate();
    partial void OnTargetSizeMbChanged(int value) => RecalculateEstimate();

    public void OnFileProbed(MediaFile mediaFile)
    {
        LastProbedDuration = mediaFile.Duration;
        RecalculateEstimate();
    }

    private void RecalculateEstimate()
    {
        if (_isRecalculating) return;
        _isRecalculating = true;
        try
        {
            if (TargetSizeMode)
            {
                if (LastProbedDuration > TimeSpan.Zero)
                    VideoBitrateKbps = SizeEstimator.CalculateBitrateForTargetSize(LastProbedDuration, (long)TargetSizeMb * 1024 * 1024, AudioBitrateKbps);
                EstimatedSizeBytes = (long)TargetSizeMb * 1024 * 1024;
            }
            else
            {
                EstimatedSizeBytes = SizeEstimator.EstimateBytes(LastProbedDuration, VideoBitrateKbps, AudioBitrateKbps);
            }
        }
        finally
        {
            _isRecalculating = false;
        }
    }

    public EncodingSettings BuildEncodingSettings(MediaFile mediaFile)
    {
        var videoCodec = SourceFormatMapper.MapVideoCodec(mediaFile.VideoCodecName);
        var settings = _settingsStore.Load();
        return new EncodingSettings
        {
            Container = SourceFormatMapper.MapContainer(mediaFile.FilePath),
            VideoCodec = videoCodec,
            AudioCodec = SourceFormatMapper.MapAudioCodec(mediaFile.AudioCodecName),
            VideoBitrateKbps = VideoBitrateKbps,
            AudioBitrateKbps = AudioBitrateKbps,
            HardwareAccel = HardwareAccelSelector.Select(videoCodec, settings.GpuAcceleration, settings.PreferredHardwareAccel, _hardwareCapabilities.AvailableEncoders),
            MaxThreads = MaxThreads,
            ProcessPriority = ProcessPriority
        };
    }

    /// <summary>Re-derives MaxThreads/ProcessPriority from AppSettings — call after startup and
    /// after Settings are saved, same trigger points as OutputSettingsViewModel.RefreshHardwareAccel.</summary>
    public void RefreshFromSettings()
    {
        var settings = _settingsStore.Load();
        MaxThreads = settings.MaxCpuThreads is > 0 ? settings.MaxCpuThreads : null;
        ProcessPriority = Enum.TryParse<System.Diagnostics.ProcessPriorityClass>(settings.ProcessPriority, out var priority)
            ? priority
            : System.Diagnostics.ProcessPriorityClass.Normal;
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void BrowseOutputFolder()
    {
        var dialog = new OpenFolderDialog { InitialDirectory = OutputFolder };
        if (dialog.ShowDialog() == true)
            OutputFolder = dialog.FolderName;
    }
}
```

(The `Microsoft.Win32.OpenFolderDialog`/`BrowseOutputFolderCommand` pair mirrors `OutputSettingsViewModel.BrowseOutputFolder` exactly — Compression needs its own output-folder picker since it has its own `OutputFolder`, separate from Convert's.)

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test --filter "FullyQualifiedName~CompressionSettingsViewModelTests"`
Expected: PASS, all 7 cases green.

- [ ] **Step 5: Run the full suite**

Run: `dotnet test`
Expected: previous total + 7, all passing.

- [ ] **Step 6: Commit**

```bash
git add src/ApriConverter.App/ViewModels/CompressionSettingsViewModel.cs tests/ApriConverter.Tests/CompressionSettingsViewModelTests.cs
git commit -m "feat(app): add CompressionSettingsViewModel (per-file format, shared bitrate/size)"
```

---

### Task 4: `CompressQueueViewModel`, navigation, and DI wiring

**Files:**
- Create: `src/ApriConverter.App/ViewModels/CompressQueueViewModel.cs`
- Modify: `src/ApriConverter.App/ViewModels/NavigationViewModel.cs`
- Modify: `src/ApriConverter.App/ViewModels/MainViewModel.cs`
- Modify: `src/ApriConverter.App/App.xaml.cs`
- Test: `tests/ApriConverter.Tests/NavigationViewModelTests.cs`

**Interfaces:**
- Consumes: `QueueViewModel` (base class), `CompressionSettingsViewModel` (Task 3), `IJobDefaultsSource` (Task 2).
- Produces: `CompressQueueViewModel : QueueViewModel` (distinct DI type — see rationale below). `AppSection.Compress`. `NavigationViewModel.IsCompressActive`. `MainViewModel.CompressionSettings` (`CompressionSettingsViewModel`), `MainViewModel.CompressQueue` (`QueueViewModel`).

- [ ] **Step 1: Write the failing navigation test**

Add to `tests/ApriConverter.Tests/NavigationViewModelTests.cs`:

```csharp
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
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test --filter "FullyQualifiedName~CurrentSection_SetToCompress"`
Expected: compile error — `AppSection.Compress` / `IsCompressActive` do not exist.

- [ ] **Step 3: Update `NavigationViewModel`**

In `src/ApriConverter.App/ViewModels/NavigationViewModel.cs`, add `Compress` to the enum and a matching computed property, notified alongside the others:

```csharp
public enum AppSection
{
    Convert,
    Compress,
    History,
    Settings,
    Edit
}
```

```csharp
public bool IsCompressActive => CurrentSection == AppSection.Compress;
```

Add `OnPropertyChanged(nameof(IsCompressActive));` to the existing `OnCurrentSectionChanged` method's body, alongside the other four `OnPropertyChanged` calls already there.

- [ ] **Step 4: Run the navigation test**

Run: `dotnet test --filter "FullyQualifiedName~NavigationViewModelTests"`
Expected: PASS (both the new test and the pre-existing `CurrentSection_SetToEdit_...` test).

- [ ] **Step 5: Add `CompressQueueViewModel`**

```csharp
using ApriConverter.App.Abstractions;
using ApriConverter.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace ApriConverter.App.ViewModels;

/// <summary>Identical to QueueViewModel in every way — exists purely as a distinct type so the
/// DI container can register two independent singletons (Convert's queue and Compression's
/// queue) without ambiguity. GetRequiredService&lt;QueueViewModel&gt;() cannot otherwise tell
/// two same-typed registrations apart.</summary>
public sealed class CompressQueueViewModel : QueueViewModel
{
    public CompressQueueViewModel(IMediaProbe mediaProbe, IConversionEngine engine, IJobDefaultsSource jobDefaults,
        ILogger<QueueViewModel>? logger = null, ISettingsStore? settingsStore = null, Action<string>? notifyBatchFinished = null)
        : base(mediaProbe, engine, jobDefaults, logger, settingsStore, notifyBatchFinished)
    {
    }
}
```

(`IMediaProbe`/`IConversionEngine`/`ISettingsStore` are in `ApriConverter.Core.Abstractions` — confirm the exact namespace by checking the `using` block at the top of the existing `QueueViewModel.cs`, and match it exactly.)

- [ ] **Step 6: Build to confirm `CompressQueueViewModel` compiles**

Run: `dotnet build`
Expected: 0 errors.

- [ ] **Step 7: Wire `MainViewModel`**

In `src/ApriConverter.App/ViewModels/MainViewModel.cs`, add two new constructor parameters and two new public properties. The constructor becomes:

```csharp
public MainViewModel(
    NavigationViewModel navigation,
    QueueViewModel queue,
    OutputSettingsViewModel outputSettings,
    HardwareInfoViewModel hardwareInfo,
    HistoryViewModel history,
    IHardwareBenchmarkService benchmarkService,
    IThumbnailService thumbnailService,
    ISettingsStore settingsStore,
    IThemeService themeService,
    CompressionSettingsViewModel compressionSettings,
    CompressQueueViewModel compressQueue)
{
    Navigation = navigation;
    Queue = queue;
    OutputSettings = outputSettings;
    HardwareInfo = hardwareInfo;
    History = history;
    _themeService = themeService;
    _thumbnailService = thumbnailService;
    CompressionSettings = compressionSettings;
    CompressQueue = compressQueue;

    History.TrackQueue(Queue);
    History.TrackQueue(CompressQueue);

    var settings = settingsStore.Load();
    OutputSettings.OutputFolder = settings.DefaultOutputFolder
        ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
    CompressionSettings.OutputFolder = OutputSettings.OutputFolder;

    // SettingsViewModel needs a back-reference to call ApplyTheme on save — constructed
    // here rather than injected via DI so the dependency direction stays one-way.
    Settings = new SettingsViewModel(settingsStore, this);
    Benchmark = new BenchmarkViewModel(benchmarkService, Settings);
}
```

Add the two new properties next to the other `public XxxViewModel Yyy { get; }` declarations at the top of the class:
```csharp
public CompressionSettingsViewModel CompressionSettings { get; }
public QueueViewModel CompressQueue { get; }
```

- [ ] **Step 8: Wire `App.xaml.cs` DI registration**

In `src/ApriConverter.App/App.xaml.cs`, add two new registrations right after the existing `QueueViewModel` factory registration (from the earlier "wire settings/notify" work):

```csharp
services.AddSingleton<CompressionSettingsViewModel>();
services.AddSingleton(sp => new CompressQueueViewModel(
    sp.GetRequiredService<IMediaProbe>(),
    sp.GetRequiredService<IConversionEngine>(),
    sp.GetRequiredService<CompressionSettingsViewModel>(),
    sp.GetService<ILogger<QueueViewModel>>(),
    sp.GetRequiredService<ISettingsStore>(),
    message => MessageBox.Show(message, "ApriConverter", MessageBoxButton.OK, MessageBoxImage.Information)));
```

In `OnStartup`, right after the existing:
```csharp
var queue = Host.Services.GetRequiredService<QueueViewModel>();
queue.Configure(settings.SimultaneousConversions, settings.MaxSimultaneousGpuJobs);
```
add:
```csharp
var compressQueue = Host.Services.GetRequiredService<CompressQueueViewModel>();
compressQueue.Configure(settings.SimultaneousConversions, settings.MaxSimultaneousGpuJobs);

var compressionSettings = Host.Services.GetRequiredService<CompressionSettingsViewModel>();
compressionSettings.RefreshFromSettings();
```

`MainWindow` is resolved via `Host.Services.GetRequiredService<MainWindow>()` further down — no change needed there; the DI container will supply `MainViewModel`'s two new constructor parameters automatically once they're registered above.

- [ ] **Step 9: Build the whole solution**

Run: `dotnet build`
Expected: 0 errors. (If `MainViewModelTests.cs` fails to compile because it constructs `MainViewModel` directly with the old constructor argument list, fix that call site to pass a `CompressionSettingsViewModel`/`CompressQueueViewModel` pair too — construct them the same way the test constructs its other fakes, e.g. `new CompressionSettingsViewModel(new HardwareCapabilities(), fakeSettingsStore)` and `new CompressQueueViewModel(fakeMediaProbe, fakeEngine, compressionSettings)`.)

- [ ] **Step 10: Run the full test suite**

Run: `dotnet test`
Expected: previous total + 1 (the new navigation test), all passing.

- [ ] **Step 11: Commit**

```bash
git add src/ApriConverter.App/ViewModels/CompressQueueViewModel.cs src/ApriConverter.App/ViewModels/NavigationViewModel.cs src/ApriConverter.App/ViewModels/MainViewModel.cs src/ApriConverter.App/App.xaml.cs tests/ApriConverter.Tests/NavigationViewModelTests.cs tests/ApriConverter.Tests/MainViewModelTests.cs
git commit -m "feat(app): wire CompressQueueViewModel + Compress nav section into DI/MainViewModel"
```

---

### Task 5: MainWindow.xaml — sidebar button + Compress section UI

**Files:**
- Modify: `src/ApriConverter.App/MainWindow.xaml`
- Modify: `src/ApriConverter.App/MainWindow.xaml.cs`

**Interfaces:**
- Consumes: `MainViewModel.CompressQueue`, `MainViewModel.CompressionSettings`, `NavigationViewModel.IsCompressActive`, `Navigation.NavigateToCommand` (all from Tasks 3-4). `AddFileCommand`/`RemoveJobCommand`/`StartQueueCommand`/`PauseAllCommand` already exist on `QueueViewModel` (unchanged).
- Produces: a new sidebar nav button, a new "COMPRESS SECTION" content block, a new code-behind handler `AddCompressFilesButton_OnClick`.

This task is manual verification only for the visual result (no automated UI tests in this codebase — matches how every other MainWindow.xaml task in this project has been verified). Build must succeed with 0 XAML errors; that's the automated gate.

- [ ] **Step 1: Add the sidebar button**

In `src/ApriConverter.App/MainWindow.xaml`, find the existing three sidebar buttons (Convert/History/Settings — look for `SideNavConvertStyle`/`SideNavHistoryStyle`/`SideNavSettingsStyle`). Add a new one for Compress right after the Convert button and before the History button:

```xml
<Button Style="{StaticResource SideNavCompressStyle}" Command="{Binding Navigation.NavigateToCommand}" CommandParameter="Compress">
    <StackPanel Orientation="Horizontal">
        <Path Width="16" Height="16" Stretch="Uniform" StrokeThickness="2" Stroke="{Binding RelativeSource={RelativeSource AncestorType=Button}, Path=Foreground}"
              Data="M8 3 L3 8 L8 13 M16 3 L21 8 L16 13 M13 21 L11 3"/>
        <TextBlock Text="Сжатие" Margin="10,0,0,0" VerticalAlignment="Center"/>
    </StackPanel>
</Button>
```

(This icon is a simple "compress inward" glyph — two chevrons pointing at a central line. It doesn't need to match any specific reference; any simple, recognizable glyph consistent with the other sidebar icons' 16x16/stroke-2 style is fine.)

- [ ] **Step 2: Add the `SideNavCompressStyle` resource**

In `src/ApriConverter.App/Themes/Controls.xaml`, add a fourth style next to `SideNavConvertStyle`/`SideNavHistoryStyle`/`SideNavSettingsStyle`:

```xml
<Style x:Key="SideNavCompressStyle" TargetType="Button" BasedOn="{StaticResource SideNavButtonStyle}">
    <Style.Triggers>
        <DataTrigger Binding="{Binding Navigation.IsCompressActive}" Value="True">
            <Setter Property="Background" Value="{DynamicResource Accent100Brush}"/>
            <Setter Property="Foreground" Value="{DynamicResource Accent700Brush}"/>
        </DataTrigger>
    </Style.Triggers>
</Style>
```

- [ ] **Step 3: Add the Compress section content block**

Find the `<!-- ============ HISTORY SECTION ============ -->` comment in `MainWindow.xaml` and insert the new section immediately BEFORE it (i.e., right after the closing of the `<!-- ============ CONVERT SECTION ============ -->` block):

```xml
<!-- ============ COMPRESS SECTION ============ -->
<Grid Visibility="{Binding Navigation.IsCompressActive, Converter={StaticResource BoolToVisibilityConverter}}">
    <Grid.RowDefinitions>
        <RowDefinition Height="*"/>
    </Grid.RowDefinitions>

    <!-- Empty state -->
    <Grid Margin="48" Visibility="{Binding CompressQueue.ShowEmptyState, Converter={StaticResource BoolToVisibilityConverter}}">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="*"/>
        </Grid.RowDefinitions>
        <StackPanel Grid.Row="0" Margin="0,0,0,20">
            <TextBlock Text="Сжатие" Style="{StaticResource H1Style}" Margin="0,0,0,6"/>
            <TextBlock Text="Перетащите файл или выберите его — задайте битрейт или размер и сожмите, формат останется прежним." Style="{StaticResource BodyMutedStyle}"/>
        </StackPanel>
        <Border Grid.Row="1" BorderBrush="{DynamicResource DividerBrush}" BorderThickness="2" StrokeDashArray="4,4">
            <Border.Style>
                <Style TargetType="Border">
                    <Setter Property="Background" Value="Transparent"/>
                </Style>
            </Border.Style>
            <StackPanel HorizontalAlignment="Center" VerticalAlignment="Center">
                <Path Width="40" Height="40" Stretch="Uniform" Stroke="{DynamicResource AccentBrush}" StrokeThickness="2" HorizontalAlignment="Center"
                      Data="M12 3 L12 15 M7 10 L12 15 L17 10 M4 19 L20 19"/>
                <TextBlock Text="Перетащите файл сюда" Style="{StaticResource H4Style}" HorizontalAlignment="Center" Margin="0,16,0,4"/>
                <TextBlock Text="Видео, которое нужно сжать" Style="{StaticResource BodyMutedStyle}" HorizontalAlignment="Center" Margin="0,0,0,16"/>
                <Button Content="Выбрать файл →" Style="{StaticResource BtnPrimaryStyle}" HorizontalAlignment="Center" Click="AddCompressFilesButton_OnClick"/>
            </StackPanel>
        </Border>
    </Grid>

    <!-- Queue table state -->
    <Grid Margin="48,40" Visibility="{Binding CompressQueue.ShowQueueTable, Converter={StaticResource BoolToVisibilityConverter}}">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="*"/>
            <RowDefinition Height="Auto"/>
        </Grid.RowDefinitions>

        <StackPanel Grid.Row="0" Margin="0,0,0,16">
            <TextBlock Text="Сжатие" Style="{StaticResource H1Style}" Margin="0,0,0,4"/>
            <TextBlock Text="{Binding CompressQueue.Items.Count, StringFormat='{}{0} файл(ов) в очереди'}" Style="{StaticResource BodyMutedStyle}"/>
        </StackPanel>

        <Border Grid.Row="1" Style="{StaticResource CardStyle}" Margin="0,0,0,20">
            <StackPanel>
                <TextBlock Text="Настройки сжатия" Style="{StaticResource FieldLabelStyle}" FontSize="14" Opacity="1"/>
                <Border Style="{StaticResource SegContainerStyle}" HorizontalAlignment="Left" Margin="0,8,0,12">
                    <StackPanel Orientation="Horizontal">
                        <RadioButton Content="По битрейту" GroupName="compresssizemode" Style="{StaticResource SegOptionFirstStyle}" IsChecked="{Binding CompressionSettings.TargetSizeMode, Converter={StaticResource InverseBoolConverter}}"/>
                        <RadioButton Content="По размеру" GroupName="compresssizemode" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding CompressionSettings.TargetSizeMode}"/>
                    </StackPanel>
                </Border>

                <StackPanel Visibility="{Binding CompressionSettings.TargetSizeMode, Converter={StaticResource InverseBoolToVisibilityConverter}}">
                    <TextBlock Style="{StaticResource FieldLabelStyle}">
                        <Run Text="Битрейт видео: "/>
                        <Run Text="{Binding CompressionSettings.VideoBitrateKbps, Mode=OneWay}"/>
                        <Run Text=" кбит/с"/>
                    </TextBlock>
                    <Slider Minimum="500" Maximum="25000" TickFrequency="100" IsSnapToTickEnabled="True" Value="{Binding CompressionSettings.VideoBitrateKbps}"/>
                </StackPanel>
                <StackPanel Visibility="{Binding CompressionSettings.TargetSizeMode, Converter={StaticResource BoolToVisibilityConverter}}">
                    <TextBlock Text="Целевой размер (МБ)" Style="{StaticResource FieldLabelStyle}"/>
                    <TextBox Text="{Binding CompressionSettings.TargetSizeMb, UpdateSourceTrigger=PropertyChanged}" Margin="0,0,0,4" Width="120" HorizontalAlignment="Left"/>
                    <Slider Minimum="1" Maximum="2000" TickFrequency="1" IsSnapToTickEnabled="True" Value="{Binding CompressionSettings.TargetSizeMb}" Margin="0,4,0,4"/>
                </StackPanel>

                <Border Background="{DynamicResource Accent100Brush}" Padding="12" Margin="0,8,0,0">
                    <TextBlock FontFamily="{DynamicResource HeadingFontFamily}" FontWeight="SemiBold" FontSize="14" Foreground="{DynamicResource Accent700Brush}">
                        <Run Text="Примерный размер файла: "/>
                        <Run Text="{Binding CompressionSettings.EstimatedSizeBytes, Mode=OneWay, Converter={StaticResource BytesToSizeConverter}}"/>
                    </TextBlock>
                </Border>
            </StackPanel>
        </Border>

        <Border Grid.Row="2" BorderThickness="0,2,0,0" BorderBrush="{DynamicResource DividerBrush}">
            <ScrollViewer VerticalScrollBarVisibility="Auto">
                <ItemsControl ItemsSource="{Binding CompressQueue.Items}" Margin="0,8,0,0">
                    <ItemsControl.ItemTemplate>
                        <DataTemplate DataType="{x:Type vm:JobItemViewModel}">
                            <Grid Margin="0,10,0,10">
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width="*"/>
                                    <ColumnDefinition Width="90"/>
                                    <ColumnDefinition Width="32"/>
                                </Grid.ColumnDefinitions>
                                <StackPanel Grid.Column="0" Orientation="Horizontal">
                                    <Path Width="16" Height="16" Stretch="Uniform" Stroke="{DynamicResource Neutral600Brush}" StrokeThickness="2"
                                          Data="M14,2 L6,2 A2,2 0 0 0 4,4 L4,20 A2,2 0 0 0 6,22 L18,22 A2,2 0 0 0 20,20 L20,8 Z M14,2 L14,8 L20,8"/>
                                    <TextBlock Text="{Binding FileName}" FontWeight="SemiBold" FontSize="13.5" Margin="10,0,0,0"
                                               TextTrimming="CharacterEllipsis" Foreground="{DynamicResource OnSurfaceBrush}"/>
                                </StackPanel>
                                <TextBlock Grid.Column="1" Text="{Binding SizeLabel}" Style="{StaticResource BodyMutedStyle}" FontSize="13" VerticalAlignment="Center"/>
                                <Button Grid.Column="2" Style="{StaticResource BtnIconStyle}" ToolTip="Удалить из очереди"
                                        Command="{Binding DataContext.CompressQueue.RemoveJobCommand, RelativeSource={RelativeSource AncestorType=Window}}"
                                        CommandParameter="{Binding JobId}">
                                    <Path Width="15" Height="15" Stretch="Uniform" Stroke="{Binding RelativeSource={RelativeSource AncestorType=Button}, Path=Foreground}" StrokeThickness="2"
                                          Data="M18 6 L6 18 M6 6 L18 18"/>
                                </Button>
                            </Grid>
                        </DataTemplate>
                    </ItemsControl.ItemTemplate>
                </ItemsControl>
            </ScrollViewer>
        </Border>

        <Grid Grid.Row="3" Margin="0,20,0,0">
            <StackPanel Orientation="Horizontal" HorizontalAlignment="Right">
                <Button Content="Добавить ещё" Style="{StaticResource BtnSecondaryStyle}" Margin="0,0,10,0" Click="AddCompressFilesButton_OnClick"/>
                <Button Content="Сжать всё →" Style="{StaticResource BtnPrimaryStyle}" Command="{Binding CompressQueue.StartQueueCommand}"/>
            </StackPanel>
        </Grid>
    </Grid>

    <!-- Progress (dark) state -->
    <Grid Background="{DynamicResource Neutral900Brush}" Visibility="{Binding CompressQueue.ShowProgress, Converter={StaticResource BoolToVisibilityConverter}}">
        <Grid Margin="48,40">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="*"/>
                <RowDefinition Height="Auto"/>
            </Grid.RowDefinitions>
            <StackPanel Grid.Row="0" Margin="0,0,0,20">
                <TextBlock Text="Сжимаем…" FontFamily="{DynamicResource HeadingFontFamily}" FontWeight="ExtraBold" FontSize="26" Foreground="{DynamicResource Neutral100Brush}" Margin="0,0,0,4"/>
                <TextBlock Text="Идёт сжатие файлов…" Foreground="{DynamicResource Neutral400Brush}" FontSize="13.5"/>
            </StackPanel>
            <ProgressBar Grid.Row="1" Style="{StaticResource ApriProgressBarStyle}" Height="6" Margin="0,0,0,28"
                         Minimum="0" Maximum="100" Value="{Binding CompressQueue.OverallProgressPercent, Mode=OneWay}"/>
            <ScrollViewer Grid.Row="2">
                <ItemsControl ItemsSource="{Binding CompressQueue.Items}">
                    <ItemsControl.ItemTemplate>
                        <DataTemplate DataType="{x:Type vm:JobItemViewModel}">
                            <Grid Margin="0,12,0,12">
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width="*"/>
                                    <ColumnDefinition Width="90"/>
                                    <ColumnDefinition Width="150"/>
                                </Grid.ColumnDefinitions>
                                <StackPanel Grid.Column="0" Margin="0,0,16,0">
                                    <TextBlock Text="{Binding FileName}" FontWeight="SemiBold" FontSize="13.5" Foreground="{DynamicResource Neutral100Brush}" TextTrimming="CharacterEllipsis" Margin="0,0,0,6"/>
                                    <ProgressBar Style="{StaticResource ApriProgressBarStyle}" Height="4"
                                                 Minimum="0" Maximum="100" Value="{Binding ProgressPercent, Mode=OneWay}"/>
                                </StackPanel>
                                <TextBlock Grid.Column="1" Text="{Binding SizeLabel}" FontSize="12.5" Foreground="{DynamicResource Neutral400Brush}" VerticalAlignment="Center"/>
                                <TextBlock Grid.Column="2" Text="{Binding Status}" FontSize="12.5" FontWeight="SemiBold" Foreground="{DynamicResource Neutral100Brush}"
                                           HorizontalAlignment="Right" VerticalAlignment="Center"/>
                            </Grid>
                        </DataTemplate>
                    </ItemsControl.ItemTemplate>
                </ItemsControl>
            </ScrollViewer>
            <StackPanel Grid.Row="3" Orientation="Horizontal" HorizontalAlignment="Right" Margin="0,24,0,0">
                <Button Content="Приостановить всё" Style="{StaticResource BtnSecondaryStyle}" Foreground="{DynamicResource Neutral100Brush}" BorderBrush="{DynamicResource Neutral600Brush}" Margin="0,0,10,0"
                        Command="{Binding CompressQueue.PauseAllCommand}"/>
                <Button Content="Завершить и открыть историю" Style="{StaticResource BtnPrimaryStyle}" Command="{Binding Navigation.NavigateToCommand}" CommandParameter="History"/>
            </StackPanel>
        </Grid>
    </Grid>
</Grid>
```

- [ ] **Step 4: Add the code-behind file-picker handler**

In `src/ApriConverter.App/MainWindow.xaml.cs`, add a new handler right after the existing `AddFilesButton_OnClick`:

```csharp
private async void AddCompressFilesButton_OnClick(object sender, RoutedEventArgs e)
{
    var dialog = new OpenFileDialog
    {
        Filter = $"{Strings.VideoFilesFilter}|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.flv;*.wmv|{Strings.AllFilesFilter}|*.*",
        Multiselect = true
    };
    if (dialog.ShowDialog() != true) return;

    var viewModel = (MainViewModel)DataContext;
    foreach (var path in dialog.FileNames)
        await viewModel.CompressQueue.AddFileCommand.ExecuteAsync(path);
}
```

- [ ] **Step 5: Make drag-and-drop section-aware**

Replace the existing `MainWindow_OnDrop`:
```csharp
private async void MainWindow_OnDrop(object sender, DragEventArgs e)
{
    if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
    if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;

    var viewModel = (MainViewModel)DataContext;
    foreach (var path in paths)
        await viewModel.Queue.AddFileCommand.ExecuteAsync(path);
}
```
with:
```csharp
private async void MainWindow_OnDrop(object sender, DragEventArgs e)
{
    if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
    if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;

    var viewModel = (MainViewModel)DataContext;
    var targetQueue = viewModel.Navigation.CurrentSection == AppSection.Compress
        ? viewModel.CompressQueue
        : viewModel.Queue;
    foreach (var path in paths)
        await targetQueue.AddFileCommand.ExecuteAsync(path);
}
```

(`AppSection` is in `ApriConverter.App.ViewModels`, already `using`'d at the top of `MainWindow.xaml.cs` since `ApriConverter.App.ViewModels` is already imported there for `MainViewModel`/`Preset` — confirm before assuming; add the `using` if it's missing.)

- [ ] **Step 6: Build the whole solution**

Run: `dotnet build`
Expected: 0 errors. XAML parse errors (mismatched tags, unknown resource keys) surface here — fix any before proceeding.

- [ ] **Step 7: Run the full test suite**

Run: `dotnet test`
Expected: same total as after Task 4 (this task is UI-only, no new automated tests — matches how every other pure-XAML task in this project's history has been verified).

- [ ] **Step 8: Manual verification (report only — cannot be automated in this environment)**

Note in the task report: `dotnet run --project src/ApriConverter.App` was NOT run (no GUI access in this environment). List what a human tester should check:
1. Sidebar shows 4 items: Convert, Сжатие, History, Settings.
2. Clicking "Сжатие" shows the empty-state dropzone.
3. Adding a file (via "Выбрать файл →" or drag-and-drop while on the Сжатие screen) transitions to the queue table, with the compression settings card visible above the file list.
4. Toggling "По битрейту"/"По размеру" swaps the slider and updates "Примерный размер файла" live.
5. Removing a row via its "×" button actually removes it (not just marks it cancelled — reuses the same `RemoveJobCommand` fixed earlier this session).
6. "Сжать всё →" transitions to the dark progress screen, converts, and "Завершить и открыть историю" routes to History, where the compressed file's entry appears alongside any Convert entries.
7. The compressed output file's container/extension matches the source file's original extension (e.g. a `.webm` input produces a `.webm_converted.webm`... — actually confirm the naming convention: `BuildOutputPath` produces `<name>_converted<ext>`, so a `video.webm` source produces `video_converted.webm`, not `.mp4`).

- [ ] **Step 9: Commit**

```bash
git add src/ApriConverter.App/MainWindow.xaml src/ApriConverter.App/MainWindow.xaml.cs src/ApriConverter.App/Themes/Controls.xaml
git commit -m "feat(app): add Compress section UI (sidebar entry, empty/queue/progress states)"
```

---

## Self-Review

**Spec coverage:**
- §2.1 (own sidebar entry, own queue, bitrate/size only, no format picker) — Task 4 (nav/DI) + Task 5 (UI). ✅
- §2.1 (no editing tools) — Task 5's Compress section template has no trim/crop/watermark controls at all. ✅
- §2.2 (Output settings / Edit-screen Compression untouched) — no task modifies those. ✅
- §3.2 (`IJobDefaultsSource`, per-file resync) — Task 2, with a regression test proving two different-format files each keep their own format through a full add-then-run cycle. ✅
- §3.3 (`CompressionSettingsViewModel`, per-file HardwareAccel) — Task 3, with a dedicated test (`BuildEncodingSettings_HardwareAccelRecalculatedPerFile_...`). ✅
- §3.4 (`SourceFormatMapper`) — Task 1. ✅
- §3.5 (shared History) — Task 4, Step 7 (`History.TrackQueue(CompressQueue)`). ✅
- §3.6 (navigation) — Task 4, Steps 1-4. ✅
- §5 (non-goals: no format picker, no editing, no History split, no 2-pass) — none of the 5 tasks introduce any of these. ✅

**Placeholder scan:** no TBD/TODO; every step has literal code, not a description of code.

**Type consistency:** `IJobDefaultsSource.BuildEncodingSettings(MediaFile)` (Task 2) is implemented identically in `OutputSettingsViewModel` (Task 2) and `CompressionSettingsViewModel` (Task 3) — same signature both places. `QueueViewModel`'s constructor parameter type (`IJobDefaultsSource jobDefaults`) matches what `CompressQueueViewModel` (Task 4) passes to `base(...)`. `MainViewModel.CompressQueue`/`CompressionSettings` property names (Task 4) match exactly what Task 5's XAML bindings reference (`CompressQueue.Items`, `CompressionSettings.TargetSizeMode`, etc.).

## Execution Handoff

Plan complete and saved to `docs/superpowers/plans/2026-09-08-phase5-compression-section-implementation.md`. Two execution options:

**1. Subagent-Driven (recommended)** - I dispatch a fresh subagent per task, review between tasks, fast iteration

**2. Inline Execution** - Execute tasks in this session using executing-plans, batch execution with checkpoints

**Which approach?**

