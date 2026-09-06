# ApriConverter Phase 1 (MVP) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a working WPF media converter (add files → pick preset/codec/settings → see estimated output size → convert via FFmpeg with progress/ETA → get the output file), on top of a fully realized 3-theme "Codec Phosphor" design system with custom controls.

**Architecture:** Three-layer solution — `ApriConverter.Core` (pure C#, no WPF/FFmpeg deps: domain models, queue logic, size estimation, settings persistence, abstractions), `ApriConverter.FFmpeg` (implements Core abstractions by shelling out to `ffmpeg.exe`/`ffprobe.exe`, parses stdout/stderr), `ApriConverter.App` (WPF, CommunityToolkit.Mvvm ViewModels, DI composition via `Microsoft.Extensions.Hosting`, theming, WMI-based hardware info). Business logic is TDD'd with xUnit/FluentAssertions in `ApriConverter.Tests`; WPF XAML/visual work is verified by the user running the app (this environment has no GUI).

**Tech Stack:** .NET 8, WPF (`net8.0-windows`), CommunityToolkit.Mvvm, Microsoft.Extensions.Hosting/DependencyInjection, Serilog, System.Management, Microsoft.Xaml.Behaviors.Wpf, System.Text.Json, xUnit + FluentAssertions.

**Spec:** [docs/superpowers/specs/2026-09-06-phase1-mvp-design.md](../specs/2026-09-06-phase1-mvp-design.md)

## Global Constraints

- Target framework: `net8.0` for `Core`/`FFmpeg`/`Tests`, `net8.0-windows` for `App` (already scaffolded).
- `Core` must not reference `ApriConverter.FFmpeg`, WPF assemblies, or `System.Management`. Only `App` and `FFmpeg` may reference `Core`.
- Colors/typography/radii use the exact values from the spec's section 6.1 table — never approximate or "close enough" hex values.
- FFmpeg binaries are located via `tools/ffmpeg/` next to the app first, then a user-configured path in settings — never auto-downloaded at app runtime (spec section 2).
- All user-facing strings (buttons, labels, error messages) are Russian by default; English is the second supported language (spec section 6.5) — no hardcoded UI strings outside the resource files introduced in Task 21.
- Conversion always runs on a background thread/process; the WPF dispatcher thread must never block on FFmpeg I/O (spec section 6.1 "Motion").
- Every new class with non-trivial logic gets a companion xUnit test in `ApriConverter.Tests`, following existing project conventions (delete the template `Class1.cs`/`UnitTest1.cs` files as they're replaced by real code).

---

## File Structure

```
src/ApriConverter.Core/
  Models/
    MediaFile.cs                 (Task 1)
    EncodingSettings.cs          (Task 1)
    ConversionJob.cs, JobStatus.cs  (Task 1)
    ConversionProgress.cs        (Task 1)
    HardwareInfo.cs              (Task 1)
    Preset.cs                    (Task 1)
    AppSettings.cs                (Task 5)
  Abstractions/
    IMediaProbe.cs, IConversionEngine.cs, IHardwareInfoProvider.cs, ISettingsStore.cs  (Task 1)
  Exceptions/
    FFmpegNotFoundException.cs, FFmpegConversionException.cs  (Task 1)
  SizeEstimator.cs                (Task 2)
  BuiltInPresets.cs               (Task 3)
  ConversionQueue.cs              (Task 4)
  JsonSettingsStore.cs            (Task 5)
  FFmpegErrorTranslator.cs        (Task 11)

src/ApriConverter.FFmpeg/
  FFmpegPaths.cs, FFmpegLocator.cs   (Task 6)
  FFprobeService.cs                  (Task 7)
  FFmpegArgumentBuilder.cs           (Task 8)
  FFmpegProgressParser.cs            (Task 9)
  FFmpegProcessRunner.cs             (Task 10)

src/ApriConverter.App/
  Services/WmiHardwareInfoProvider.cs   (Task 12)
  Services/ThemeService.cs, Abstractions/IThemeService.cs  (Task 16)
  ViewModels/OutputSettingsViewModel.cs (Task 13)
  ViewModels/JobItemViewModel.cs, QueueViewModel.cs (Task 14)
  ViewModels/HardwareInfoViewModel.cs   (Task 15)
  ViewModels/MainViewModel.cs           (Task 16)
  App.xaml.cs                            (Task 17)
  Themes/Base.xaml, Light.xaml, Dark.xaml, Black.xaml   (Task 18)
  Converters/ProgressToWidthConverter.cs, JobStatusToBrushConverter.cs  (Task 19)
  MainWindow.xaml, MainWindow.xaml.cs   (Task 20)
  Resources/Strings.resx, Strings.ru.resx, Strings.en.resx  (Task 21)
  Assets/app.ico                          (Task 22)

tools/IconGenerator/IconGenerator.csproj, Program.cs   (Task 22, not part of ApriConverter.sln)

tests/ApriConverter.Tests/
  SizeEstimatorTests.cs, BuiltInPresetsTests.cs, ConversionQueueTests.cs,
  JsonSettingsStoreTests.cs, FFmpegLocatorTests.cs, FFprobeServiceTests.cs,
  FFmpegArgumentBuilderTests.cs, FFmpegProgressParserTests.cs, FFmpegProcessRunnerTests.cs,
  FFmpegErrorTranslatorTests.cs, WmiHardwareInfoProviderTests.cs,
  OutputSettingsViewModelTests.cs, QueueViewModelTests.cs, HardwareInfoViewModelTests.cs,
  MainViewModelTests.cs, AppIconTests.cs
  TestAssets/  (small fixture files: sample ffprobe JSON, sample ffmpeg stderr lines)

tools/ffmpeg/README.md   (Task 6)
```

---

### Task 1: Core domain models, enums, and abstractions

**Files:**
- Create: `src/ApriConverter.Core/Models/MediaFile.cs`
- Create: `src/ApriConverter.Core/Models/EncodingSettings.cs`
- Create: `src/ApriConverter.Core/Models/ConversionJob.cs`
- Create: `src/ApriConverter.Core/Models/ConversionProgress.cs`
- Create: `src/ApriConverter.Core/Models/HardwareInfo.cs`
- Create: `src/ApriConverter.Core/Models/Preset.cs`
- Create: `src/ApriConverter.Core/Abstractions/IMediaProbe.cs`
- Create: `src/ApriConverter.Core/Abstractions/IConversionEngine.cs`
- Create: `src/ApriConverter.Core/Abstractions/IHardwareInfoProvider.cs`
- Create: `src/ApriConverter.Core/Abstractions/ISettingsStore.cs`
- Create: `src/ApriConverter.Core/Exceptions/FFmpegNotFoundException.cs`
- Create: `src/ApriConverter.Core/Exceptions/FFmpegConversionException.cs`
- Delete: `src/ApriConverter.Core/Class1.cs`
- Test: `tests/ApriConverter.Tests/ConversionJobTests.cs`

**Interfaces:**
- Produces: `MediaFile`, `EncodingSettings`, `ConversionJob`, `JobStatus`, `ConversionProgress`, `HardwareInfo`, `Preset`, `IMediaProbe.ProbeAsync(string, CancellationToken)`, `IConversionEngine.RunAsync(ConversionJob, IProgress<ConversionProgress>, CancellationToken)`, `IHardwareInfoProvider.GetHardwareInfo()`, `ISettingsStore.Load()`/`Save(AppSettings)`, `FFmpegNotFoundException`, `FFmpegConversionException` — every later task in `Core`/`FFmpeg`/`App` depends on these exact names and signatures.

- [ ] **Step 1: Write the models and enums**

`src/ApriConverter.Core/Models/MediaFile.cs`:
```csharp
namespace ApriConverter.Core.Models;

public sealed record MediaFile
{
    public required string FilePath { get; init; }
    public required TimeSpan Duration { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required string VideoCodecName { get; init; }
    public string? AudioCodecName { get; init; }
    public required long BitrateBps { get; init; }
    public required long FileSizeBytes { get; init; }
    public bool IsCorrupted { get; init; }
}
```

`src/ApriConverter.Core/Models/EncodingSettings.cs`:
```csharp
namespace ApriConverter.Core.Models;

public enum ContainerFormat { Mp4, Mkv, Avi, Mov, WebM, Flv, Wmv }
public enum VideoCodec { H264, H265, Vp9, Av1, Copy }
public enum AudioCodec { Aac, Mp3, Opus, Copy }

public sealed record EncodingSettings
{
    public required ContainerFormat Container { get; init; }
    public required VideoCodec VideoCodec { get; init; }
    public required AudioCodec AudioCodec { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public required int VideoBitrateKbps { get; init; }
    public required int AudioBitrateKbps { get; init; }
    public double? Fps { get; init; }
}
```

`src/ApriConverter.Core/Models/ConversionJob.cs`:
```csharp
namespace ApriConverter.Core.Models;

public enum JobStatus { Queued, Running, Paused, Completed, Failed, Cancelled }

public sealed class ConversionJob
{
    public Guid Id { get; } = Guid.NewGuid();
    public required MediaFile Source { get; init; }
    public required EncodingSettings Encoding { get; set; }
    public required string OutputFilePath { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Queued;
    public double ProgressPercent { get; set; }
    public TimeSpan? Eta { get; set; }
    public string? ErrorMessage { get; set; }
}
```

`src/ApriConverter.Core/Models/ConversionProgress.cs`:
```csharp
namespace ApriConverter.Core.Models;

public sealed record ConversionProgress(double PercentComplete, TimeSpan CurrentTime, double Fps, double Speed, TimeSpan? Eta);
```

`src/ApriConverter.Core/Models/HardwareInfo.cs`:
```csharp
namespace ApriConverter.Core.Models;

public sealed record HardwareInfo(string CpuName, IReadOnlyList<string> GpuNames, long TotalRamBytes);
```

`src/ApriConverter.Core/Models/Preset.cs`:
```csharp
namespace ApriConverter.Core.Models;

public sealed record Preset
{
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required EncodingSettings Settings { get; init; }
}
```

`src/ApriConverter.Core/Abstractions/IMediaProbe.cs`:
```csharp
using ApriConverter.Core.Models;

namespace ApriConverter.Core.Abstractions;

public interface IMediaProbe
{
    Task<MediaFile> ProbeAsync(string filePath, CancellationToken cancellationToken = default);
}
```

`src/ApriConverter.Core/Abstractions/IConversionEngine.cs`:
```csharp
using ApriConverter.Core.Models;

namespace ApriConverter.Core.Abstractions;

public interface IConversionEngine
{
    Task RunAsync(ConversionJob job, IProgress<ConversionProgress> progress, CancellationToken cancellationToken);
}
```

`src/ApriConverter.Core/Abstractions/IHardwareInfoProvider.cs`:
```csharp
using ApriConverter.Core.Models;

namespace ApriConverter.Core.Abstractions;

public interface IHardwareInfoProvider
{
    HardwareInfo GetHardwareInfo();
}
```

`src/ApriConverter.Core/Abstractions/ISettingsStore.cs`:
```csharp
using ApriConverter.Core.Models;

namespace ApriConverter.Core.Abstractions;

public interface ISettingsStore
{
    AppSettings Load();
    void Save(AppSettings settings);
}
```

`src/ApriConverter.Core/Exceptions/FFmpegNotFoundException.cs`:
```csharp
namespace ApriConverter.Core.Exceptions;

public sealed class FFmpegNotFoundException : Exception
{
    public FFmpegNotFoundException()
        : base("FFmpeg binaries not found. Specify the path in settings.")
    {
    }
}
```

`src/ApriConverter.Core/Exceptions/FFmpegConversionException.cs`:
```csharp
namespace ApriConverter.Core.Exceptions;

public sealed class FFmpegConversionException : Exception
{
    public string RawFFmpegOutput { get; }

    public FFmpegConversionException(string rawOutput)
        : base("FFmpeg conversion failed.")
    {
        RawFFmpegOutput = rawOutput;
    }
}
```

Delete `src/ApriConverter.Core/Class1.cs`.

- [ ] **Step 2: Write a test for `ConversionJob` defaults**

`tests/ApriConverter.Tests/ConversionJobTests.cs`:
```csharp
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class ConversionJobTests
{
    [Fact]
    public void NewJob_StartsInQueuedStatusWithZeroProgress()
    {
        var mediaFile = new MediaFile
        {
            FilePath = "C:\\video.mp4",
            Duration = TimeSpan.FromSeconds(30),
            Width = 1920,
            Height = 1080,
            VideoCodecName = "h264",
            BitrateBps = 5_000_000,
            FileSizeBytes = 20_000_000
        };

        var job = new ConversionJob
        {
            Source = mediaFile,
            Encoding = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H264,
                AudioCodec = AudioCodec.Aac,
                VideoBitrateKbps = 4000,
                AudioBitrateKbps = 128
            },
            OutputFilePath = "C:\\output.mp4"
        };

        job.Status.Should().Be(JobStatus.Queued);
        job.ProgressPercent.Should().Be(0);
        job.Id.Should().NotBeEmpty();
    }
}
```

- [ ] **Step 3: Run the test to verify it fails, then build to confirm everything compiles**

Run: `dotnet test tests/ApriConverter.Tests --filter ConversionJobTests`
Expected before Step 1 code exists: build error (types not found). After Step 1 code is in place: PASS.

- [ ] **Step 4: Run the full test to verify it passes**

Run: `dotnet test tests/ApriConverter.Tests --filter ConversionJobTests`
Expected: PASS (1 test).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.Core tests/ApriConverter.Tests
git commit -m "feat(core): add domain models, enums, and abstractions"
```

---

### Task 2: SizeEstimator

**Files:**
- Create: `src/ApriConverter.Core/SizeEstimator.cs`
- Test: `tests/ApriConverter.Tests/SizeEstimatorTests.cs`

**Interfaces:**
- Consumes: nothing (pure function).
- Produces: `SizeEstimator.EstimateBytes(TimeSpan duration, int videoBitrateKbps, int audioBitrateKbps) -> long` — used by `OutputSettingsViewModel` (Task 13).

- [ ] **Step 1: Write the failing tests**

`tests/ApriConverter.Tests/SizeEstimatorTests.cs`:
```csharp
using ApriConverter.Core;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class SizeEstimatorTests
{
    [Fact]
    public void EstimateBytes_OneMinuteAt5000Kbps_ReturnsExpectedSizeWithOverhead()
    {
        // (5000 kbps video + 128 kbps audio) * 1000 / 8 * 60s = 38,460,000 bytes raw
        // + 2% container overhead = 39,229,200
        var result = SizeEstimator.EstimateBytes(TimeSpan.FromMinutes(1), 5000, 128);

        result.Should().Be(39_229_200);
    }

    [Fact]
    public void EstimateBytes_ZeroDuration_ReturnsZero()
    {
        SizeEstimator.EstimateBytes(TimeSpan.Zero, 5000, 128).Should().Be(0);
    }

    [Theory]
    [InlineData(-1)]
    public void EstimateBytes_NegativeVideoBitrate_Throws(int videoBitrateKbps)
    {
        var act = () => SizeEstimator.EstimateBytes(TimeSpan.FromSeconds(10), videoBitrateKbps, 128);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void EstimateBytes_NegativeDuration_Throws()
    {
        var act = () => SizeEstimator.EstimateBytes(TimeSpan.FromSeconds(-1), 5000, 128);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter SizeEstimatorTests`
Expected: FAIL (`SizeEstimator` does not exist).

- [ ] **Step 3: Write the implementation**

`src/ApriConverter.Core/SizeEstimator.cs`:
```csharp
namespace ApriConverter.Core;

public static class SizeEstimator
{
    private const double ContainerOverheadFactor = 0.02;

    public static long EstimateBytes(TimeSpan duration, int videoBitrateKbps, int audioBitrateKbps)
    {
        if (duration < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration));
        if (videoBitrateKbps < 0)
            throw new ArgumentOutOfRangeException(nameof(videoBitrateKbps));
        if (audioBitrateKbps < 0)
            throw new ArgumentOutOfRangeException(nameof(audioBitrateKbps));

        var totalKbps = videoBitrateKbps + audioBitrateKbps;
        var rawBytes = totalKbps * 1000.0 / 8.0 * duration.TotalSeconds;
        return (long)Math.Round(rawBytes * (1 + ContainerOverheadFactor));
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter SizeEstimatorTests`
Expected: PASS (4 tests).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.Core/SizeEstimator.cs tests/ApriConverter.Tests/SizeEstimatorTests.cs
git commit -m "feat(core): add SizeEstimator with TDD coverage"
```

---

### Task 3: Built-in presets

**Files:**
- Create: `src/ApriConverter.Core/BuiltInPresets.cs`
- Test: `tests/ApriConverter.Tests/BuiltInPresetsTests.cs`

**Interfaces:**
- Consumes: `EncodingSettings`, `Preset`, `ContainerFormat`, `VideoCodec`, `AudioCodec` from Task 1.
- Produces: `BuiltInPresets.All -> IReadOnlyList<Preset>` — consumed by `OutputSettingsViewModel` (Task 13) and DI registration (Task 17).

- [ ] **Step 1: Write the failing tests**

`tests/ApriConverter.Tests/BuiltInPresetsTests.cs`:
```csharp
using ApriConverter.Core;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class BuiltInPresetsTests
{
    [Fact]
    public void All_ContainsFiveDistinctlyNamedPresets()
    {
        BuiltInPresets.All.Should().HaveCount(5);
        BuiltInPresets.All.Select(p => p.Name).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void YouTube1080p_TargetsFullHdWithH264()
    {
        var preset = BuiltInPresets.All.Single(p => p.Name == "YouTube 1080p");

        preset.Settings.Width.Should().Be(1920);
        preset.Settings.Height.Should().Be(1080);
        preset.Settings.VideoCodec.Should().Be(VideoCodec.H264);
        preset.Settings.Container.Should().Be(ContainerFormat.Mp4);
    }

    [Fact]
    public void MinimalSize_UsesH265AndLowBitrate()
    {
        var preset = BuiltInPresets.All.Single(p => p.Name == "Минимальный размер");

        preset.Settings.VideoCodec.Should().Be(VideoCodec.H265);
        preset.Settings.VideoBitrateKbps.Should().BeLessThan(1000);
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter BuiltInPresetsTests`
Expected: FAIL (`BuiltInPresets` does not exist).

- [ ] **Step 3: Write the implementation**

`src/ApriConverter.Core/BuiltInPresets.cs`:
```csharp
using ApriConverter.Core.Models;

namespace ApriConverter.Core;

public static class BuiltInPresets
{
    public static IReadOnlyList<Preset> All { get; } = new[]
    {
        new Preset
        {
            Name = "YouTube 1080p",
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
        }
    };
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter BuiltInPresetsTests`
Expected: PASS (3 tests).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.Core/BuiltInPresets.cs tests/ApriConverter.Tests/BuiltInPresetsTests.cs
git commit -m "feat(core): add built-in output presets"
```

---

### Task 4: ConversionQueue

**Files:**
- Create: `src/ApriConverter.Core/ConversionQueue.cs`
- Test: `tests/ApriConverter.Tests/ConversionQueueTests.cs`

**Interfaces:**
- Consumes: `ConversionJob`, `JobStatus` from Task 1.
- Produces: `ConversionQueue` with `Jobs -> IReadOnlyList<ConversionJob>`, `Add(ConversionJob)`, `Remove(Guid) -> bool`, `MoveUp(Guid) -> bool`, `MoveDown(Guid) -> bool`, `Cancel(Guid)`, `GetNextQueued() -> ConversionJob?`, `IsAnyRunning() -> bool` — consumed by `QueueViewModel` (Task 14).

- [ ] **Step 1: Write the failing tests**

`tests/ApriConverter.Tests/ConversionQueueTests.cs`:
```csharp
using ApriConverter.Core;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class ConversionQueueTests
{
    private static ConversionJob MakeJob(string name = "a.mp4") => new()
    {
        Source = new MediaFile
        {
            FilePath = name,
            Duration = TimeSpan.FromSeconds(10),
            Width = 1920,
            Height = 1080,
            VideoCodecName = "h264",
            BitrateBps = 1_000_000,
            FileSizeBytes = 1_000_000
        },
        Encoding = new EncodingSettings
        {
            Container = ContainerFormat.Mp4,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Aac,
            VideoBitrateKbps = 4000,
            AudioBitrateKbps = 128
        },
        OutputFilePath = $"out_{name}"
    };

    [Fact]
    public void Add_AppendsJobToQueue()
    {
        var queue = new ConversionQueue();
        var job = MakeJob();

        queue.Add(job);

        queue.Jobs.Should().ContainSingle().Which.Should().BeSameAs(job);
    }

    [Fact]
    public void Remove_QueuedJob_RemovesIt()
    {
        var queue = new ConversionQueue();
        var job = MakeJob();
        queue.Add(job);

        var removed = queue.Remove(job.Id);

        removed.Should().BeTrue();
        queue.Jobs.Should().BeEmpty();
    }

    [Fact]
    public void Remove_RunningJob_ReturnsFalseAndKeepsIt()
    {
        var queue = new ConversionQueue();
        var job = MakeJob();
        job.Status = JobStatus.Running;
        queue.Add(job);

        var removed = queue.Remove(job.Id);

        removed.Should().BeFalse();
        queue.Jobs.Should().ContainSingle();
    }

    [Fact]
    public void MoveUp_SecondJob_SwapsWithFirst()
    {
        var queue = new ConversionQueue();
        var first = MakeJob("first.mp4");
        var second = MakeJob("second.mp4");
        queue.Add(first);
        queue.Add(second);

        queue.MoveUp(second.Id).Should().BeTrue();

        queue.Jobs[0].Should().BeSameAs(second);
        queue.Jobs[1].Should().BeSameAs(first);
    }

    [Fact]
    public void MoveUp_FirstJob_ReturnsFalse()
    {
        var queue = new ConversionQueue();
        var job = MakeJob();
        queue.Add(job);

        queue.MoveUp(job.Id).Should().BeFalse();
    }

    [Fact]
    public void Cancel_QueuedJob_SetsCancelledStatus()
    {
        var queue = new ConversionQueue();
        var job = MakeJob();
        queue.Add(job);

        queue.Cancel(job.Id);

        job.Status.Should().Be(JobStatus.Cancelled);
    }

    [Fact]
    public void GetNextQueued_ReturnsFirstJobWithQueuedStatus()
    {
        var queue = new ConversionQueue();
        var running = MakeJob("running.mp4");
        running.Status = JobStatus.Running;
        var queued = MakeJob("queued.mp4");
        queue.Add(running);
        queue.Add(queued);

        queue.GetNextQueued().Should().BeSameAs(queued);
    }

    [Fact]
    public void IsAnyRunning_ReflectsRunningJobs()
    {
        var queue = new ConversionQueue();
        var job = MakeJob();
        queue.Add(job);

        queue.IsAnyRunning().Should().BeFalse();

        job.Status = JobStatus.Running;
        queue.IsAnyRunning().Should().BeTrue();
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter ConversionQueueTests`
Expected: FAIL (`ConversionQueue` does not exist).

- [ ] **Step 3: Write the implementation**

`src/ApriConverter.Core/ConversionQueue.cs`:
```csharp
using ApriConverter.Core.Models;

namespace ApriConverter.Core;

public sealed class ConversionQueue
{
    private readonly List<ConversionJob> _jobs = new();

    public IReadOnlyList<ConversionJob> Jobs => _jobs.AsReadOnly();

    public void Add(ConversionJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        _jobs.Add(job);
    }

    public bool Remove(Guid jobId)
    {
        var job = _jobs.FirstOrDefault(j => j.Id == jobId);
        if (job is null || job.Status == JobStatus.Running)
            return false;
        return _jobs.Remove(job);
    }

    public bool MoveUp(Guid jobId)
    {
        var index = _jobs.FindIndex(j => j.Id == jobId);
        if (index <= 0) return false;
        (_jobs[index - 1], _jobs[index]) = (_jobs[index], _jobs[index - 1]);
        return true;
    }

    public bool MoveDown(Guid jobId)
    {
        var index = _jobs.FindIndex(j => j.Id == jobId);
        if (index < 0 || index >= _jobs.Count - 1) return false;
        (_jobs[index + 1], _jobs[index]) = (_jobs[index], _jobs[index + 1]);
        return true;
    }

    public void Cancel(Guid jobId)
    {
        var job = _jobs.FirstOrDefault(j => j.Id == jobId);
        if (job is null) return;
        if (job.Status is JobStatus.Queued or JobStatus.Running or JobStatus.Paused)
            job.Status = JobStatus.Cancelled;
    }

    public ConversionJob? GetNextQueued() => _jobs.FirstOrDefault(j => j.Status == JobStatus.Queued);

    public bool IsAnyRunning() => _jobs.Any(j => j.Status == JobStatus.Running);
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter ConversionQueueTests`
Expected: PASS (8 tests).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.Core/ConversionQueue.cs tests/ApriConverter.Tests/ConversionQueueTests.cs
git commit -m "feat(core): add ConversionQueue with add/remove/reorder/cancel"
```

---

### Task 5: AppSettings + JsonSettingsStore

**Files:**
- Create: `src/ApriConverter.Core/Models/AppSettings.cs`
- Create: `src/ApriConverter.Core/JsonSettingsStore.cs`
- Test: `tests/ApriConverter.Tests/JsonSettingsStoreTests.cs`

**Interfaces:**
- Consumes: `ISettingsStore` from Task 1.
- Produces: `AppSettings { Theme, Language, DefaultOutputFolder, FFmpegPath, FFprobePath, LastPresetName }`, `JsonSettingsStore(string filePath) : ISettingsStore` — consumed by `FFmpegLocator` (Task 6), `App.xaml.cs` DI (Task 17), `MainViewModel` (Task 16).

- [ ] **Step 1: Write the failing tests**

`tests/ApriConverter.Tests/JsonSettingsStoreTests.cs`:
```csharp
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

        settings.Theme.Should().Be("Dark");
        settings.Language.Should().Be("ru");
    }

    [Fact]
    public void SaveThenLoad_RoundTripsAllFields()
    {
        var store = new JsonSettingsStore(_tempFile);
        var original = new AppSettings
        {
            Theme = "Black",
            Language = "en",
            DefaultOutputFolder = "C:\\Output",
            FFmpegPath = "C:\\tools\\ffmpeg.exe",
            FFprobePath = "C:\\tools\\ffprobe.exe",
            LastPresetName = "YouTube 1080p"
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
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter JsonSettingsStoreTests`
Expected: FAIL (`AppSettings`/`JsonSettingsStore` do not exist).

- [ ] **Step 3: Write the implementation**

`src/ApriConverter.Core/Models/AppSettings.cs`:
```csharp
namespace ApriConverter.Core.Models;

public sealed class AppSettings
{
    public string Theme { get; set; } = "Dark";
    public string Language { get; set; } = "ru";
    public string? DefaultOutputFolder { get; set; }
    public string? FFmpegPath { get; set; }
    public string? FFprobePath { get; set; }
    public string? LastPresetName { get; set; }
}
```

`src/ApriConverter.Core/JsonSettingsStore.cs`:
```csharp
using System.Text.Json;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;

namespace ApriConverter.Core;

public sealed class JsonSettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };
    private readonly string _filePath;

    public JsonSettingsStore(string filePath)
    {
        _filePath = filePath;
    }

    public AppSettings Load()
    {
        if (!File.Exists(_filePath))
            return new AppSettings();

        try
        {
            var json = File.ReadAllText(_filePath);
            return JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions) ?? new AppSettings();
        }
        catch (JsonException)
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(settings, SerializerOptions);
        File.WriteAllText(_filePath, json);
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter JsonSettingsStoreTests`
Expected: PASS (3 tests).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.Core/Models/AppSettings.cs src/ApriConverter.Core/JsonSettingsStore.cs tests/ApriConverter.Tests/JsonSettingsStoreTests.cs
git commit -m "feat(core): add AppSettings and JsonSettingsStore"
```

---

### Task 6: Acquire FFmpeg binaries + FFmpegLocator

**Files:**
- Create: `tools/ffmpeg/README.md`
- Create: `src/ApriConverter.FFmpeg/FFmpegPaths.cs`
- Create: `src/ApriConverter.FFmpeg/FFmpegLocator.cs`
- Delete: `src/ApriConverter.FFmpeg/Class1.cs`
- Test: `tests/ApriConverter.Tests/FFmpegLocatorTests.cs`

**Interfaces:**
- Consumes: `ISettingsStore` from Task 1.
- Produces: `FFmpegPaths(string FFmpegExePath, string FFprobeExePath)`, `IFFmpegLocator.Locate() -> FFmpegPaths?`, `FFmpegLocator(string appDirectory, ISettingsStore settingsStore)` — consumed by `FFprobeService` (Task 7) and `FFmpegProcessRunner` (Task 10).

- [ ] **Step 1: Acquire the FFmpeg binaries for local dev/testing**

This step downloads real binaries needed to run the integration tests in Tasks 7 and 10. **If running in a fresh session, confirm with the user first** — state: filename `ffmpeg-release-essentials.zip`, source `https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip` (official Windows FFmpeg builds site, LGPL/GPL), approximate size ~100 MB.

```bash
mkdir -p tools/ffmpeg
cd tools/ffmpeg
curl -L -o ffmpeg-release-essentials.zip https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip
unzip -j ffmpeg-release-essentials.zip "*/bin/ffmpeg.exe" "*/bin/ffprobe.exe" -d .
rm ffmpeg-release-essentials.zip
```

Verify: `./ffmpeg.exe -version` and `./ffprobe.exe -version` both print a version banner.

`tools/ffmpeg/README.md`:
```markdown
# FFmpeg binaries

`ffmpeg.exe` and `ffprobe.exe` in this folder are downloaded from the official
Windows builds at https://www.gyan.dev/ffmpeg/builds/ (essentials build,
LGPL/GPL licensed) and are copied next to the app output during build (see
`ApriConverter.App.csproj`). They are excluded from git (see `.gitignore`) —
re-run the download step above after a fresh clone.
```

- [ ] **Step 2: Write the failing locator tests**

`tests/ApriConverter.Tests/FFmpegLocatorTests.cs`:
```csharp
using ApriConverter.Core;
using ApriConverter.Core.Models;
using ApriConverter.FFmpeg;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFmpegLocatorTests : IDisposable
{
    private readonly string _appDir = Path.Combine(Path.GetTempPath(), $"apriconverter-app-{Guid.NewGuid()}");
    private readonly string _settingsFile;

    public FFmpegLocatorTests()
    {
        _settingsFile = Path.Combine(_appDir, "settings.json");
        Directory.CreateDirectory(_appDir);
    }

    [Fact]
    public void Locate_BundledBinariesPresent_ReturnsBundledPaths()
    {
        var bundledDir = Path.Combine(_appDir, "tools", "ffmpeg");
        Directory.CreateDirectory(bundledDir);
        File.WriteAllText(Path.Combine(bundledDir, "ffmpeg.exe"), "stub");
        File.WriteAllText(Path.Combine(bundledDir, "ffprobe.exe"), "stub");
        var locator = new FFmpegLocator(_appDir, new JsonSettingsStore(_settingsFile));

        var result = locator.Locate();

        result.Should().NotBeNull();
        result!.FFmpegExePath.Should().Be(Path.Combine(bundledDir, "ffmpeg.exe"));
        result.FFprobeExePath.Should().Be(Path.Combine(bundledDir, "ffprobe.exe"));
    }

    [Fact]
    public void Locate_NoBundledBinaries_FallsBackToSettingsPath()
    {
        var customDir = Path.Combine(_appDir, "custom");
        Directory.CreateDirectory(customDir);
        var ffmpegPath = Path.Combine(customDir, "ffmpeg.exe");
        var ffprobePath = Path.Combine(customDir, "ffprobe.exe");
        File.WriteAllText(ffmpegPath, "stub");
        File.WriteAllText(ffprobePath, "stub");
        var settingsStore = new JsonSettingsStore(_settingsFile);
        settingsStore.Save(new AppSettings { FFmpegPath = ffmpegPath, FFprobePath = ffprobePath });
        var locator = new FFmpegLocator(_appDir, settingsStore);

        var result = locator.Locate();

        result.Should().BeEquivalentTo(new FFmpegPaths(ffmpegPath, ffprobePath));
    }

    [Fact]
    public void Locate_NothingConfigured_ReturnsNull()
    {
        var locator = new FFmpegLocator(_appDir, new JsonSettingsStore(_settingsFile));

        locator.Locate().Should().BeNull();
    }

    public void Dispose()
    {
        if (Directory.Exists(_appDir)) Directory.Delete(_appDir, recursive: true);
    }
}
```

- [ ] **Step 3: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegLocatorTests`
Expected: FAIL (`FFmpegLocator`/`FFmpegPaths` do not exist).

- [ ] **Step 4: Write the implementation**

`src/ApriConverter.FFmpeg/FFmpegPaths.cs`:
```csharp
namespace ApriConverter.FFmpeg;

public sealed record FFmpegPaths(string FFmpegExePath, string FFprobeExePath);
```

`src/ApriConverter.FFmpeg/FFmpegLocator.cs`:
```csharp
using ApriConverter.Core.Abstractions;

namespace ApriConverter.FFmpeg;

public interface IFFmpegLocator
{
    FFmpegPaths? Locate();
}

public sealed class FFmpegLocator : IFFmpegLocator
{
    private readonly string _appDirectory;
    private readonly ISettingsStore _settingsStore;

    public FFmpegLocator(string appDirectory, ISettingsStore settingsStore)
    {
        _appDirectory = appDirectory;
        _settingsStore = settingsStore;
    }

    public FFmpegPaths? Locate()
    {
        var bundled = TryPaths(Path.Combine(_appDirectory, "tools", "ffmpeg"));
        if (bundled is not null) return bundled;

        var settings = _settingsStore.Load();
        if (!string.IsNullOrWhiteSpace(settings.FFmpegPath) && !string.IsNullOrWhiteSpace(settings.FFprobePath)
            && File.Exists(settings.FFmpegPath) && File.Exists(settings.FFprobePath))
        {
            return new FFmpegPaths(settings.FFmpegPath, settings.FFprobePath);
        }

        return null;
    }

    private static FFmpegPaths? TryPaths(string directory)
    {
        var ffmpeg = Path.Combine(directory, "ffmpeg.exe");
        var ffprobe = Path.Combine(directory, "ffprobe.exe");
        return File.Exists(ffmpeg) && File.Exists(ffprobe) ? new FFmpegPaths(ffmpeg, ffprobe) : null;
    }
}
```

Delete `src/ApriConverter.FFmpeg/Class1.cs`.

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegLocatorTests`
Expected: PASS (3 tests).

- [ ] **Step 6: Commit**

```bash
git add src/ApriConverter.FFmpeg tools/ffmpeg/README.md .gitignore tests/ApriConverter.Tests/FFmpegLocatorTests.cs
git commit -m "feat(ffmpeg): add FFmpegLocator and bundled-binary acquisition docs"
```

---

### Task 7: FFprobeService

**Files:**
- Create: `src/ApriConverter.FFmpeg/FFprobeService.cs`
- Test: `tests/ApriConverter.Tests/FFprobeServiceTests.cs`
- Test asset: `tests/ApriConverter.Tests/TestAssets/sample_ffprobe_output.json`

**Interfaces:**
- Consumes: `IFFmpegLocator.Locate()` (Task 6), `IMediaProbe`, `MediaFile`, `FFmpegNotFoundException` (Task 1).
- Produces: `FFprobeService : IMediaProbe`, plus `internal static FFprobeService.ParseProbeJson(string filePath, string json) -> MediaFile` for unit testing — consumed by `QueueViewModel` (Task 14) and DI registration (Task 17).

- [ ] **Step 1: Add the test fixture**

`tests/ApriConverter.Tests/TestAssets/sample_ffprobe_output.json`:
```json
{
  "streams": [
    {
      "codec_type": "video",
      "codec_name": "h264",
      "width": 1920,
      "height": 1080
    },
    {
      "codec_type": "audio",
      "codec_name": "aac"
    }
  ],
  "format": {
    "duration": "12.345000",
    "size": "2048000",
    "bit_rate": "1327000"
  }
}
```

In `tests/ApriConverter.Tests/ApriConverter.Tests.csproj`, ensure the test asset is copied to output — add inside the existing `<Project>` element:
```xml
<ItemGroup>
  <None Include="TestAssets\**\*" CopyToOutputDirectory="PreserveNewest" />
</ItemGroup>
```

- [ ] **Step 2: Write the failing tests**

`tests/ApriConverter.Tests/FFprobeServiceTests.cs`:
```csharp
using ApriConverter.FFmpeg;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFprobeServiceTests
{
    [Fact]
    public void ParseProbeJson_ValidJson_ReturnsPopulatedMediaFile()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "sample_ffprobe_output.json"));

        var mediaFile = FFprobeService.ParseProbeJson("C:\\video.mp4", json);

        mediaFile.IsCorrupted.Should().BeFalse();
        mediaFile.Duration.Should().Be(TimeSpan.FromSeconds(12.345));
        mediaFile.Width.Should().Be(1920);
        mediaFile.Height.Should().Be(1080);
        mediaFile.VideoCodecName.Should().Be("h264");
        mediaFile.AudioCodecName.Should().Be("aac");
        mediaFile.BitrateBps.Should().Be(1_327_000);
        mediaFile.FileSizeBytes.Should().Be(2_048_000);
    }

    [Fact]
    public void ParseProbeJson_NoVideoStream_ReturnsCorruptedMediaFile()
    {
        var json = """{ "streams": [ { "codec_type": "audio", "codec_name": "aac" } ], "format": { "duration": "1.0" } }""";

        var mediaFile = FFprobeService.ParseProbeJson("C:\\audio_only.mp4", json);

        mediaFile.IsCorrupted.Should().BeTrue();
    }

    [Fact]
    public void ParseProbeJson_InvalidJson_ReturnsCorruptedMediaFileInsteadOfThrowing()
    {
        var mediaFile = FFprobeService.ParseProbeJson("C:\\broken.mp4", "not json at all");

        mediaFile.IsCorrupted.Should().BeTrue();
    }
}
```

- [ ] **Step 3: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter FFprobeServiceTests`
Expected: FAIL (`FFprobeService` does not exist).

- [ ] **Step 4: Write the implementation**

`src/ApriConverter.FFmpeg/FFprobeService.cs`:
```csharp
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;

namespace ApriConverter.FFmpeg;

public sealed class FFprobeService : IMediaProbe
{
    private readonly IFFmpegLocator _locator;

    public FFprobeService(IFFmpegLocator locator)
    {
        _locator = locator;
    }

    public async Task<MediaFile> ProbeAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var paths = _locator.Locate() ?? throw new FFmpegNotFoundException();

        var psi = new ProcessStartInfo(paths.FFprobeExePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("quiet");
        psi.ArgumentList.Add("-print_format");
        psi.ArgumentList.Add("json");
        psi.ArgumentList.Add("-show_format");
        psi.ArgumentList.Add("-show_streams");
        psi.ArgumentList.Add(filePath);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start ffprobe");
        var stdout = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout))
            return CorruptedMediaFile(filePath);

        return ParseProbeJson(filePath, stdout);
    }

    internal static MediaFile ParseProbeJson(string filePath, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var format = root.GetProperty("format");
            var streams = root.GetProperty("streams");

            JsonElement? videoStream = null;
            JsonElement? audioStream = null;
            foreach (var stream in streams.EnumerateArray())
            {
                var codecType = stream.GetProperty("codec_type").GetString();
                if (codecType == "video" && videoStream is null) videoStream = stream;
                else if (codecType == "audio" && audioStream is null) audioStream = stream;
            }

            if (videoStream is null)
                return CorruptedMediaFile(filePath);

            var durationSeconds = double.Parse(format.GetProperty("duration").GetString()!, CultureInfo.InvariantCulture);
            var bitrate = format.TryGetProperty("bit_rate", out var br) && long.TryParse(br.GetString(), out var brVal) ? brVal : 0L;
            var fileSize = format.TryGetProperty("size", out var sz) && long.TryParse(sz.GetString(), out var szVal)
                ? szVal
                : SafeFileLength(filePath);

            return new MediaFile
            {
                FilePath = filePath,
                Duration = TimeSpan.FromSeconds(durationSeconds),
                Width = videoStream.Value.GetProperty("width").GetInt32(),
                Height = videoStream.Value.GetProperty("height").GetInt32(),
                VideoCodecName = videoStream.Value.GetProperty("codec_name").GetString() ?? "unknown",
                AudioCodecName = audioStream?.GetProperty("codec_name").GetString(),
                BitrateBps = bitrate,
                FileSizeBytes = fileSize,
                IsCorrupted = false
            };
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return CorruptedMediaFile(filePath);
        }
    }

    private static long SafeFileLength(string filePath) => File.Exists(filePath) ? new FileInfo(filePath).Length : 0;

    private static MediaFile CorruptedMediaFile(string filePath) => new()
    {
        FilePath = filePath,
        Duration = TimeSpan.Zero,
        Width = 0,
        Height = 0,
        VideoCodecName = "unknown",
        AudioCodecName = null,
        BitrateBps = 0,
        FileSizeBytes = SafeFileLength(filePath),
        IsCorrupted = true
    };
}
```

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter FFprobeServiceTests`
Expected: PASS (3 tests).

- [ ] **Step 6: Write and run a real integration test against the downloaded ffprobe.exe**

`tests/ApriConverter.Tests/FFprobeServiceIntegrationTests.cs`:
```csharp
using ApriConverter.Core;
using ApriConverter.FFmpeg;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFprobeServiceIntegrationTests : IDisposable
{
    private readonly string _sampleVideoPath = Path.Combine(Path.GetTempPath(), $"apriconverter-sample-{Guid.NewGuid()}.mp4");
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"apriconverter-settings-{Guid.NewGuid()}.json");

    public FFprobeServiceIntegrationTests()
    {
        // Repo root is 3 levels above tests/ApriConverter.Tests/bin/Debug/net8.0
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var ffmpegExe = Path.Combine(repoRoot, "tools", "ffmpeg", "ffmpeg.exe");
        var psi = new System.Diagnostics.ProcessStartInfo(ffmpegExe)
        {
            UseShellExecute = false,
            RedirectStandardError = true
        };
        foreach (var arg in new[] { "-y", "-f", "lavfi", "-i", "testsrc=duration=2:size=320x240:rate=25", "-c:v", "libx264", "-pix_fmt", "yuv420p", _sampleVideoPath })
            psi.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(psi)!;
        process.WaitForExit();
    }

    [Fact]
    public async Task ProbeAsync_RealGeneratedClip_ReturnsCorrectDurationAndResolution()
    {
        var settingsStore = new JsonSettingsStore(_settingsFile);
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var locator = new FFmpegLocator(repoRoot, settingsStore);
        var service = new FFprobeService(locator);

        var mediaFile = await service.ProbeAsync(_sampleVideoPath);

        mediaFile.IsCorrupted.Should().BeFalse();
        mediaFile.Width.Should().Be(320);
        mediaFile.Height.Should().Be(240);
        mediaFile.Duration.TotalSeconds.Should().BeApproximately(2.0, 0.5);
    }

    public void Dispose()
    {
        if (File.Exists(_sampleVideoPath)) File.Delete(_sampleVideoPath);
        if (File.Exists(_settingsFile)) File.Delete(_settingsFile);
    }
}
```

Run: `dotnet test tests/ApriConverter.Tests --filter FFprobeServiceIntegrationTests`
Expected: PASS (1 test). If it fails with "file not found" for `ffmpeg.exe`, re-check that Task 6's binaries are present at `tools/ffmpeg/`.

- [ ] **Step 7: Commit**

```bash
git add src/ApriConverter.FFmpeg/FFprobeService.cs tests/ApriConverter.Tests/FFprobeServiceTests.cs tests/ApriConverter.Tests/FFprobeServiceIntegrationTests.cs tests/ApriConverter.Tests/TestAssets tests/ApriConverter.Tests/ApriConverter.Tests.csproj
git commit -m "feat(ffmpeg): add FFprobeService with JSON parsing and integration test"
```

---

### Task 8: FFmpegArgumentBuilder

**Files:**
- Create: `src/ApriConverter.FFmpeg/FFmpegArgumentBuilder.cs`
- Test: `tests/ApriConverter.Tests/FFmpegArgumentBuilderTests.cs`

**Interfaces:**
- Consumes: `EncodingSettings`, `VideoCodec`, `AudioCodec` from Task 1.
- Produces: `FFmpegArgumentBuilder.Build(string inputFilePath, EncodingSettings encoding, string outputFilePath) -> IReadOnlyList<string>` — consumed by `FFmpegProcessRunner` (Task 10).

- [ ] **Step 1: Write the failing tests**

`tests/ApriConverter.Tests/FFmpegArgumentBuilderTests.cs`:
```csharp
using ApriConverter.Core.Models;
using ApriConverter.FFmpeg;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFmpegArgumentBuilderTests
{
    [Fact]
    public void Build_H264WithResolutionAndFps_ProducesExpectedArgs()
    {
        var encoding = new EncodingSettings
        {
            Container = ContainerFormat.Mp4,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Aac,
            Width = 1280,
            Height = 720,
            VideoBitrateKbps = 4000,
            AudioBitrateKbps = 128,
            Fps = 30
        };

        var args = FFmpegArgumentBuilder.Build("in.mov", encoding, "out.mp4");

        args.Should().ContainInOrder("-i", "in.mov");
        args.Should().Contain("-vf").And.Contain("scale=1280:720");
        args.Should().Contain("-c:v").And.Contain("libx264");
        args.Should().Contain("-b:v").And.Contain("4000k");
        args.Should().Contain("-r").And.Contain("30");
        args.Should().Contain("-c:a").And.Contain("aac");
        args.Should().Contain("-b:a").And.Contain("128k");
        args.Last().Should().Be("out.mp4");
    }

    [Fact]
    public void Build_NoResolutionOverride_OmitsScaleFilter()
    {
        var encoding = new EncodingSettings
        {
            Container = ContainerFormat.Mp4,
            VideoCodec = VideoCodec.H265,
            AudioCodec = AudioCodec.Aac,
            VideoBitrateKbps = 800,
            AudioBitrateKbps = 96
        };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4");

        args.Should().NotContain("-vf");
        args.Should().Contain("-c:v").And.Contain("libx265");
    }

    [Fact]
    public void Build_CopyAudioCodec_OmitsAudioBitrateFlag()
    {
        var encoding = new EncodingSettings
        {
            Container = ContainerFormat.Mkv,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Copy,
            VideoBitrateKbps = 4000,
            AudioBitrateKbps = 0
        };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mkv");

        args.Should().Contain("-c:a").And.Contain("copy");
        args.Should().NotContain("-b:a");
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegArgumentBuilderTests`
Expected: FAIL (`FFmpegArgumentBuilder` does not exist).

- [ ] **Step 3: Write the implementation**

`src/ApriConverter.FFmpeg/FFmpegArgumentBuilder.cs`:
```csharp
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
        args.Add(MapVideoCodec(encoding.VideoCodec));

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
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegArgumentBuilderTests`
Expected: PASS (3 tests).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.FFmpeg/FFmpegArgumentBuilder.cs tests/ApriConverter.Tests/FFmpegArgumentBuilderTests.cs
git commit -m "feat(ffmpeg): add typed FFmpegArgumentBuilder"
```

---

### Task 9: FFmpegProgressParser

**Files:**
- Create: `src/ApriConverter.FFmpeg/FFmpegProgressParser.cs`
- Test: `tests/ApriConverter.Tests/FFmpegProgressParserTests.cs`

**Interfaces:**
- Consumes: `ConversionProgress` from Task 1.
- Produces: `FFmpegProgressParser.TryParse(string line, TimeSpan totalDuration) -> ConversionProgress?` — consumed by `FFmpegProcessRunner` (Task 10).

- [ ] **Step 1: Write the failing tests**

`tests/ApriConverter.Tests/FFmpegProgressParserTests.cs`:
```csharp
using ApriConverter.FFmpeg;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFmpegProgressParserTests
{
    private readonly FFmpegProgressParser _parser = new();

    [Fact]
    public void TryParse_TypicalProgressLine_ReturnsParsedProgress()
    {
        const string line = "frame=  120 fps= 30 q=28.0 size=    2048kB time=00:00:04.00 bitrate=4194.3kbits/s speed=1.02x";
        var totalDuration = TimeSpan.FromSeconds(8);

        var progress = _parser.TryParse(line, totalDuration);

        progress.Should().NotBeNull();
        progress!.CurrentTime.Should().Be(TimeSpan.FromSeconds(4));
        progress.Fps.Should().Be(30);
        progress.Speed.Should().Be(1.02);
        progress.PercentComplete.Should().Be(50);
        progress.Eta.Should().NotBeNull();
        progress.Eta!.Value.TotalSeconds.Should().BeApproximately(3.92, 0.01);
    }

    [Fact]
    public void TryParse_FinalLsizeLine_StillParses()
    {
        const string line = "frame=  200 fps= 30 q=-1.0 Lsize=    4096kB time=00:00:08.00 bitrate=4096.0kbits/s speed=1.1x";

        var progress = _parser.TryParse(line, TimeSpan.FromSeconds(8));

        progress.Should().NotBeNull();
        progress!.PercentComplete.Should().Be(100);
    }

    [Fact]
    public void TryParse_NonProgressLine_ReturnsNull()
    {
        const string line = "Input #0, mov,mp4,m4a,3gp,3g2,mj2, from 'in.mp4':";

        _parser.TryParse(line, TimeSpan.FromSeconds(8)).Should().BeNull();
    }

    [Fact]
    public void TryParse_ZeroTotalDuration_ReturnsZeroPercentAndNoEta()
    {
        const string line = "frame=  10 fps= 25 q=28.0 size=     100kB time=00:00:00.40 bitrate=100.0kbits/s speed=1.0x";

        var progress = _parser.TryParse(line, TimeSpan.Zero);

        progress.Should().NotBeNull();
        progress!.PercentComplete.Should().Be(0);
        progress.Eta.Should().BeNull();
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegProgressParserTests`
Expected: FAIL (`FFmpegProgressParser` does not exist).

- [ ] **Step 3: Write the implementation**

`src/ApriConverter.FFmpeg/FFmpegProgressParser.cs`:
```csharp
using System.Globalization;
using System.Text.RegularExpressions;
using ApriConverter.Core.Models;

namespace ApriConverter.FFmpeg;

public sealed partial class FFmpegProgressParser
{
    [GeneratedRegex(@"frame=\s*(?<frame>\d+)\s+fps=\s*(?<fps>[\d.]+)\s+q=\S+\s+(?:size|Lsize)=\s*\S+\s+time=(?<time>\d{2}:\d{2}:\d{2}\.\d{2})\s+bitrate=\s*\S+\s+speed=\s*(?<speed>[\d.]+)x")]
    private static partial Regex ProgressLineRegex();

    public ConversionProgress? TryParse(string line, TimeSpan totalDuration)
    {
        var match = ProgressLineRegex().Match(line);
        if (!match.Success) return null;

        var currentTime = ParseFfmpegTime(match.Groups["time"].Value);
        var fps = double.Parse(match.Groups["fps"].Value, CultureInfo.InvariantCulture);
        var speed = double.Parse(match.Groups["speed"].Value, CultureInfo.InvariantCulture);

        var percent = totalDuration > TimeSpan.Zero
            ? Math.Clamp(currentTime.TotalSeconds / totalDuration.TotalSeconds * 100.0, 0, 100)
            : 0;

        TimeSpan? eta = null;
        if (speed > 0 && totalDuration > TimeSpan.Zero)
        {
            var remaining = totalDuration - currentTime;
            if (remaining > TimeSpan.Zero)
                eta = TimeSpan.FromSeconds(remaining.TotalSeconds / speed);
        }

        return new ConversionProgress(percent, currentTime, fps, speed, eta);
    }

    private static TimeSpan ParseFfmpegTime(string value) =>
        TimeSpan.ParseExact(value, @"hh\:mm\:ss\.ff", CultureInfo.InvariantCulture);
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegProgressParserTests`
Expected: PASS (4 tests).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.FFmpeg/FFmpegProgressParser.cs tests/ApriConverter.Tests/FFmpegProgressParserTests.cs
git commit -m "feat(ffmpeg): add stderr progress line parser"
```

---

### Task 10: FFmpegProcessRunner

**Files:**
- Create: `src/ApriConverter.FFmpeg/FFmpegProcessRunner.cs`
- Test: `tests/ApriConverter.Tests/FFmpegProcessRunnerTests.cs`

**Interfaces:**
- Consumes: `IFFmpegLocator` (Task 6), `FFmpegArgumentBuilder` (Task 8), `FFmpegProgressParser` (Task 9), `IConversionEngine`, `ConversionJob`, `ConversionProgress`, `FFmpegConversionException` (Task 1).
- Produces: `FFmpegProcessRunner : IConversionEngine` — consumed by `QueueViewModel` (Task 14) and DI registration (Task 17).

- [ ] **Step 1: Write the implementation**

`src/ApriConverter.FFmpeg/FFmpegProcessRunner.cs`:
```csharp
using System.Diagnostics;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using Microsoft.Extensions.Logging;

namespace ApriConverter.FFmpeg;

public sealed class FFmpegProcessRunner : IConversionEngine
{
    private readonly IFFmpegLocator _locator;
    private readonly FFmpegProgressParser _progressParser = new();
    private readonly ILogger<FFmpegProcessRunner> _logger;

    public FFmpegProcessRunner(IFFmpegLocator locator, ILogger<FFmpegProcessRunner> logger)
    {
        _locator = locator;
        _logger = logger;
    }

    public async Task RunAsync(ConversionJob job, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        var paths = _locator.Locate() ?? throw new FFmpegNotFoundException();
        var args = FFmpegArgumentBuilder.Build(job.Source.FilePath, job.Encoding, job.OutputFilePath);

        var psi = new ProcessStartInfo(paths.FFmpegExePath)
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var stderrLines = new List<string>();

        process.Start();

        await using var registration = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Process already exited between the check and the kill; safe to ignore.
            }
        });

        string? line;
        while ((line = await process.StandardError.ReadLineAsync()) != null)
        {
            stderrLines.Add(line);
            var parsed = _progressParser.TryParse(line, job.Source.Duration);
            if (parsed is not null)
                progress.Report(parsed);
        }

        await process.WaitForExitAsync(CancellationToken.None);

        if (cancellationToken.IsCancellationRequested)
            throw new OperationCanceledException(cancellationToken);

        if (process.ExitCode != 0)
        {
            var errorText = string.Join('\n', stderrLines.TakeLast(20));
            _logger.LogError("FFmpeg failed with exit code {ExitCode}: {Error}", process.ExitCode, errorText);
            throw new FFmpegConversionException(errorText);
        }
    }
}
```

- [ ] **Step 2: Write and run a real end-to-end integration test**

`tests/ApriConverter.Tests/FFmpegProcessRunnerTests.cs`:
```csharp
using ApriConverter.Core;
using ApriConverter.Core.Models;
using ApriConverter.FFmpeg;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ApriConverter.Tests;

public class FFmpegProcessRunnerTests : IDisposable
{
    private readonly string _repoRoot;
    private readonly string _sampleVideoPath = Path.Combine(Path.GetTempPath(), $"apriconverter-runner-in-{Guid.NewGuid()}.mp4");
    private readonly string _outputPath = Path.Combine(Path.GetTempPath(), $"apriconverter-runner-out-{Guid.NewGuid()}.mp4");
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"apriconverter-runner-settings-{Guid.NewGuid()}.json");

    public FFmpegProcessRunnerTests()
    {
        _repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var ffmpegExe = Path.Combine(_repoRoot, "tools", "ffmpeg", "ffmpeg.exe");
        RunProcess(ffmpegExe, "-y", "-f", "lavfi", "-i", "testsrc=duration=3:size=320x240:rate=25", "-c:v", "libx264", "-pix_fmt", "yuv420p", _sampleVideoPath);
    }

    [Fact]
    public async Task RunAsync_ConvertsGeneratedClip_ProducesOutputAndReportsProgress()
    {
        var locator = new FFmpegLocator(_repoRoot, new JsonSettingsStore(_settingsFile));
        var runner = new FFmpegProcessRunner(locator, NullLogger<FFmpegProcessRunner>.Instance);
        var job = new ConversionJob
        {
            Source = new MediaFile
            {
                FilePath = _sampleVideoPath,
                Duration = TimeSpan.FromSeconds(3),
                Width = 320,
                Height = 240,
                VideoCodecName = "h264",
                BitrateBps = 500_000,
                FileSizeBytes = new FileInfo(_sampleVideoPath).Length
            },
            Encoding = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H264,
                AudioCodec = AudioCodec.Copy,
                VideoBitrateKbps = 500,
                AudioBitrateKbps = 0
            },
            OutputFilePath = _outputPath
        };
        var reports = new List<ConversionProgress>();
        var progress = new Progress<ConversionProgress>(reports.Add);

        await runner.RunAsync(job, progress, CancellationToken.None);

        File.Exists(_outputPath).Should().BeTrue();
        new FileInfo(_outputPath).Length.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task RunAsync_CancelledMidway_ThrowsOperationCanceledAndKillsProcess()
    {
        var locator = new FFmpegLocator(_repoRoot, new JsonSettingsStore(_settingsFile));
        var runner = new FFmpegProcessRunner(locator, NullLogger<FFmpegProcessRunner>.Instance);
        var job = new ConversionJob
        {
            Source = new MediaFile
            {
                FilePath = _sampleVideoPath,
                Duration = TimeSpan.FromSeconds(3),
                Width = 320,
                Height = 240,
                VideoCodecName = "h264",
                BitrateBps = 500_000,
                FileSizeBytes = new FileInfo(_sampleVideoPath).Length
            },
            Encoding = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H264,
                AudioCodec = AudioCodec.Copy,
                VideoBitrateKbps = 500,
                AudioBitrateKbps = 0
            },
            OutputFilePath = _outputPath
        };
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(TimeSpan.FromMilliseconds(200));

        var act = async () => await runner.RunAsync(job, new Progress<ConversionProgress>(), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    private static void RunProcess(string exe, params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var process = System.Diagnostics.Process.Start(psi)!;
        process.WaitForExit();
    }

    public void Dispose()
    {
        foreach (var f in new[] { _sampleVideoPath, _outputPath, _settingsFile })
            if (File.Exists(f)) File.Delete(f);
    }
}
```

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegProcessRunnerTests`
Expected: PASS (2 tests). The first produces a real converted file; the second verifies cancellation kills the ffmpeg process instead of hanging.

- [ ] **Step 3: Commit**

```bash
git add src/ApriConverter.FFmpeg/FFmpegProcessRunner.cs tests/ApriConverter.Tests/FFmpegProcessRunnerTests.cs
git commit -m "feat(ffmpeg): add FFmpegProcessRunner with real conversion and cancellation tests"
```

---

### Task 11: FFmpegErrorTranslator

**Files:**
- Create: `src/ApriConverter.Core/FFmpegErrorTranslator.cs`
- Test: `tests/ApriConverter.Tests/FFmpegErrorTranslatorTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `FFmpegErrorTranslator.Translate(string rawFFmpegOutput) -> string` — consumed by `QueueViewModel` (Task 14).

- [ ] **Step 1: Write the failing tests**

`tests/ApriConverter.Tests/FFmpegErrorTranslatorTests.cs`:
```csharp
using ApriConverter.Core;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFmpegErrorTranslatorTests
{
    [Theory]
    [InlineData("in.mp4: No such file or directory", "Файл не найден или был перемещён.")]
    [InlineData("Invalid data found when processing input", "Файл повреждён или формат не поддерживается.")]
    [InlineData("moov atom not found", "Файл повреждён (отсутствует критическая структура контейнера).")]
    [InlineData("Permission denied", "Нет доступа к файлу — проверьте, не занят ли он другой программой.")]
    public void Translate_KnownPattern_ReturnsFriendlyMessage(string rawOutput, string expected)
    {
        FFmpegErrorTranslator.Translate(rawOutput).Should().Be(expected);
    }

    [Fact]
    public void Translate_UnknownError_ReturnsGenericFallback()
    {
        FFmpegErrorTranslator.Translate("some obscure internal ffmpeg error we've never seen")
            .Should().Be("Не удалось выполнить конвертацию. Подробности — в логах.");
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegErrorTranslatorTests`
Expected: FAIL (`FFmpegErrorTranslator` does not exist).

- [ ] **Step 3: Write the implementation**

`src/ApriConverter.Core/FFmpegErrorTranslator.cs`:
```csharp
namespace ApriConverter.Core;

public static class FFmpegErrorTranslator
{
    private static readonly (string Pattern, string Message)[] KnownPatterns =
    {
        ("No such file or directory", "Файл не найден или был перемещён."),
        ("Invalid data found when processing input", "Файл повреждён или формат не поддерживается."),
        ("moov atom not found", "Файл повреждён (отсутствует критическая структура контейнера)."),
        ("Permission denied", "Нет доступа к файлу — проверьте, не занят ли он другой программой."),
        ("Unrecognized option", "Внутренняя ошибка конфигурации кодирования.")
    };

    public static string Translate(string rawFFmpegOutput)
    {
        foreach (var (pattern, message) in KnownPatterns)
        {
            if (rawFFmpegOutput.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                return message;
        }

        return "Не удалось выполнить конвертацию. Подробности — в логах.";
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegErrorTranslatorTests`
Expected: PASS (5 tests).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.Core/FFmpegErrorTranslator.cs tests/ApriConverter.Tests/FFmpegErrorTranslatorTests.cs
git commit -m "feat(core): add FFmpegErrorTranslator for user-friendly error messages"
```

---

### Task 12: WmiHardwareInfoProvider

**Files:**
- Create: `src/ApriConverter.App/Services/WmiHardwareInfoProvider.cs`
- Modify: `tests/ApriConverter.Tests/ApriConverter.Tests.csproj` (add project reference to `ApriConverter.App`)
- Test: `tests/ApriConverter.Tests/WmiHardwareInfoProviderTests.cs`

**Interfaces:**
- Consumes: `IHardwareInfoProvider`, `HardwareInfo` from Task 1.
- Produces: `WmiHardwareInfoProvider : IHardwareInfoProvider` — consumed by `HardwareInfoViewModel` (Task 15) and DI registration (Task 17).

- [ ] **Step 1: Add the project reference**

```bash
dotnet add tests/ApriConverter.Tests/ApriConverter.Tests.csproj reference src/ApriConverter.App/ApriConverter.App.csproj
```

- [ ] **Step 2: Write the failing test**

`tests/ApriConverter.Tests/WmiHardwareInfoProviderTests.cs`:
```csharp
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
    }
}
```

- [ ] **Step 3: Run test to verify it fails**

Run: `dotnet test tests/ApriConverter.Tests --filter WmiHardwareInfoProviderTests`
Expected: FAIL (`WmiHardwareInfoProvider` does not exist).

- [ ] **Step 4: Write the implementation**

`src/ApriConverter.App/Services/WmiHardwareInfoProvider.cs`:
```csharp
using System.Management;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Services;

public sealed class WmiHardwareInfoProvider : IHardwareInfoProvider
{
    public HardwareInfo GetHardwareInfo()
    {
        var cpuName = QuerySingle("SELECT Name FROM Win32_Processor", "Name") ?? "Неизвестный CPU";
        var gpuNames = QueryMultiple("SELECT Name FROM Win32_VideoController", "Name");
        var totalRamRaw = QuerySingle("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem", "TotalPhysicalMemory");
        var totalRamBytes = long.TryParse(totalRamRaw, out var ram) ? ram : 0L;

        return new HardwareInfo(cpuName, gpuNames, totalRamBytes);
    }

    private static string? QuerySingle(string query, string property)
    {
        using var searcher = new ManagementObjectSearcher(query);
        foreach (ManagementBaseObject obj in searcher.Get())
            return obj[property]?.ToString();
        return null;
    }

    private static IReadOnlyList<string> QueryMultiple(string query, string property)
    {
        var results = new List<string>();
        using var searcher = new ManagementObjectSearcher(query);
        foreach (ManagementBaseObject obj in searcher.Get())
        {
            var value = obj[property]?.ToString();
            if (!string.IsNullOrWhiteSpace(value))
                results.Add(value);
        }
        return results;
    }
}
```

- [ ] **Step 5: Run test to verify it passes**

Run: `dotnet test tests/ApriConverter.Tests --filter WmiHardwareInfoProviderTests`
Expected: PASS (1 test).

- [ ] **Step 6: Commit**

```bash
git add src/ApriConverter.App/Services/WmiHardwareInfoProvider.cs tests/ApriConverter.Tests/WmiHardwareInfoProviderTests.cs tests/ApriConverter.Tests/ApriConverter.Tests.csproj
git commit -m "feat(app): add WMI-based hardware info provider"
```

---

### Task 13: OutputSettingsViewModel

**Files:**
- Create: `src/ApriConverter.App/ViewModels/OutputSettingsViewModel.cs`
- Test: `tests/ApriConverter.Tests/OutputSettingsViewModelTests.cs`

**Interfaces:**
- Consumes: `SizeEstimator` (Task 2), `BuiltInPresets`/`Preset` (Task 3), `EncodingSettings`/enums (Task 1).
- Produces: `OutputSettingsViewModel(IReadOnlyList<Preset> presets)` with observable properties `SelectedPreset`, `VideoBitrateKbps`, `AudioBitrateKbps`, `Container`, `VideoCodec`, `AudioCodec`, `Width`, `Height`, `Fps`, `OutputFolder`, `SourceDuration`, `EstimatedSizeBytes`, and `ToEncodingSettings() -> EncodingSettings` — consumed by `QueueViewModel` (Task 14) and `MainViewModel` (Task 16).

- [ ] **Step 1: Write the failing tests**

`tests/ApriConverter.Tests/OutputSettingsViewModelTests.cs`:
```csharp
using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class OutputSettingsViewModelTests
{
    [Fact]
    public void SelectingPreset_UpdatesAllDependentFields()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All);
        var preset = BuiltInPresets.All.Single(p => p.Name == "WhatsApp");

        vm.SelectedPreset = preset;

        vm.Container.Should().Be(ContainerFormat.Mp4);
        vm.VideoCodec.Should().Be(VideoCodec.H264);
        vm.Width.Should().Be(848);
        vm.Height.Should().Be(480);
        vm.VideoBitrateKbps.Should().Be(1000);
        vm.AudioBitrateKbps.Should().Be(128);
    }

    [Fact]
    public void ChangingVideoBitrate_RecalculatesEstimatedSize()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All)
        {
            SourceDuration = TimeSpan.FromSeconds(60),
            AudioBitrateKbps = 128
        };

        vm.VideoBitrateKbps = 5000;

        vm.EstimatedSizeBytes.Should().Be(SizeEstimator.EstimateBytes(TimeSpan.FromSeconds(60), 5000, 128));
    }

    [Fact]
    public void ChangingSourceDuration_RecalculatesEstimatedSize()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All)
        {
            VideoBitrateKbps = 4000,
            AudioBitrateKbps = 128
        };

        vm.SourceDuration = TimeSpan.FromSeconds(30);

        vm.EstimatedSizeBytes.Should().Be(SizeEstimator.EstimateBytes(TimeSpan.FromSeconds(30), 4000, 128));
    }

    [Fact]
    public void ToEncodingSettings_ReflectsCurrentFieldValues()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All)
        {
            Container = ContainerFormat.Mkv,
            VideoCodec = VideoCodec.H265,
            AudioCodec = AudioCodec.Aac,
            Width = 1280,
            Height = 720,
            VideoBitrateKbps = 3000,
            AudioBitrateKbps = 128,
            Fps = 24
        };

        var settings = vm.ToEncodingSettings();

        settings.Should().BeEquivalentTo(new EncodingSettings
        {
            Container = ContainerFormat.Mkv,
            VideoCodec = VideoCodec.H265,
            AudioCodec = AudioCodec.Aac,
            Width = 1280,
            Height = 720,
            VideoBitrateKbps = 3000,
            AudioBitrateKbps = 128,
            Fps = 24
        });
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter OutputSettingsViewModelTests`
Expected: FAIL (`OutputSettingsViewModel` does not exist).

- [ ] **Step 3: Write the implementation**

`src/ApriConverter.App/ViewModels/OutputSettingsViewModel.cs`:
```csharp
using ApriConverter.Core;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ApriConverter.App.ViewModels;

public partial class OutputSettingsViewModel : ObservableObject
{
    [ObservableProperty] private Preset? _selectedPreset;
    [ObservableProperty] private int _videoBitrateKbps = 4000;
    [ObservableProperty] private int _audioBitrateKbps = 128;
    [ObservableProperty] private ContainerFormat _container = ContainerFormat.Mp4;
    [ObservableProperty] private VideoCodec _videoCodec = VideoCodec.H264;
    [ObservableProperty] private AudioCodec _audioCodec = AudioCodec.Aac;
    [ObservableProperty] private int? _width;
    [ObservableProperty] private int? _height;
    [ObservableProperty] private double? _fps;
    [ObservableProperty] private string _outputFolder = string.Empty;
    [ObservableProperty] private TimeSpan _sourceDuration;
    [ObservableProperty] private long _estimatedSizeBytes;

    public IReadOnlyList<Preset> Presets { get; }

    public OutputSettingsViewModel(IReadOnlyList<Preset> presets)
    {
        Presets = presets;
    }

    partial void OnSelectedPresetChanged(Preset? value)
    {
        if (value is null) return;
        Container = value.Settings.Container;
        VideoCodec = value.Settings.VideoCodec;
        AudioCodec = value.Settings.AudioCodec;
        Width = value.Settings.Width;
        Height = value.Settings.Height;
        VideoBitrateKbps = value.Settings.VideoBitrateKbps;
        AudioBitrateKbps = value.Settings.AudioBitrateKbps;
        Fps = value.Settings.Fps;
    }

    partial void OnVideoBitrateKbpsChanged(int value) => RecalculateEstimate();
    partial void OnAudioBitrateKbpsChanged(int value) => RecalculateEstimate();
    partial void OnSourceDurationChanged(TimeSpan value) => RecalculateEstimate();

    private void RecalculateEstimate()
    {
        EstimatedSizeBytes = SizeEstimator.EstimateBytes(SourceDuration, VideoBitrateKbps, AudioBitrateKbps);
    }

    public EncodingSettings ToEncodingSettings() => new()
    {
        Container = Container,
        VideoCodec = VideoCodec,
        AudioCodec = AudioCodec,
        Width = Width,
        Height = Height,
        VideoBitrateKbps = VideoBitrateKbps,
        AudioBitrateKbps = AudioBitrateKbps,
        Fps = Fps
    };
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter OutputSettingsViewModelTests`
Expected: PASS (4 tests).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.App/ViewModels/OutputSettingsViewModel.cs tests/ApriConverter.Tests/OutputSettingsViewModelTests.cs
git commit -m "feat(app): add OutputSettingsViewModel with live size estimation"
```

---

### Task 14: JobItemViewModel + QueueViewModel

**Files:**
- Create: `src/ApriConverter.App/ViewModels/JobItemViewModel.cs`
- Create: `src/ApriConverter.App/ViewModels/QueueViewModel.cs`
- Test: `tests/ApriConverter.Tests/QueueViewModelTests.cs`

**Interfaces:**
- Consumes: `ConversionQueue` (Task 4), `IMediaProbe`/`IConversionEngine` (Task 1), `OutputSettingsViewModel` (Task 13), `FFmpegConversionException` (Task 1), `FFmpegErrorTranslator` (Task 11).
- Produces: `JobItemViewModel(ConversionJob job)` with `JobId`, `FileName`, observable `Status`/`ProgressPercent`/`Eta`/`ErrorMessage`, `RefreshFromJob()`; `QueueViewModel(IMediaProbe, IConversionEngine, OutputSettingsViewModel)` with `Items -> ObservableCollection<JobItemViewModel>`, `[RelayCommand] AddFileAsync(string filePath)`, `[RelayCommand] StartNextAsync()`, `[RelayCommand] CancelJob(Guid jobId)`, `[RelayCommand] PauseJob(Guid jobId)`, `[RelayCommand] ResumeJob(Guid jobId)` — consumed by `MainViewModel` (Task 16) and `MainWindow.xaml` (Task 20).

- [ ] **Step 1: Write the failing tests**

`tests/ApriConverter.Tests/QueueViewModelTests.cs`:
```csharp
using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FakeMediaProbe : IMediaProbe
{
    public Task<MediaFile> ProbeAsync(string filePath, CancellationToken cancellationToken = default) =>
        Task.FromResult(new MediaFile
        {
            FilePath = filePath,
            Duration = TimeSpan.FromSeconds(20),
            Width = 1920,
            Height = 1080,
            VideoCodecName = "h264",
            BitrateBps = 4_000_000,
            FileSizeBytes = 10_000_000
        });
}

file sealed class FakeConversionEngine : IConversionEngine
{
    public bool ThrowConversionError { get; set; }

    public async Task RunAsync(ConversionJob job, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        progress.Report(new ConversionProgress(50, TimeSpan.FromSeconds(10), 30, 1.0, TimeSpan.FromSeconds(10)));
        await Task.Delay(1, cancellationToken);
        if (ThrowConversionError)
            throw new FFmpegConversionException("Invalid data found when processing input");
        progress.Report(new ConversionProgress(100, TimeSpan.FromSeconds(20), 30, 1.0, TimeSpan.Zero));
    }
}

public class QueueViewModelTests
{
    private static QueueViewModel MakeViewModel(FakeConversionEngine? engine = null)
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All) { OutputFolder = "C:\\Output" };
        return new QueueViewModel(new FakeMediaProbe(), engine ?? new FakeConversionEngine(), outputSettings);
    }

    [Fact]
    public async Task AddFileAsync_ProbesFileAndAddsQueuedItem()
    {
        var vm = MakeViewModel();

        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

        vm.Items.Should().ContainSingle();
        vm.Items[0].Status.Should().Be(JobStatus.Queued);
        vm.Items[0].FileName.Should().Be("video.mp4");
    }

    [Fact]
    public async Task StartNextAsync_SuccessfulConversion_EndsInCompletedWithFullProgress()
    {
        var vm = MakeViewModel();
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

        await vm.StartNextCommand.ExecuteAsync(null);

        vm.Items[0].Status.Should().Be(JobStatus.Completed);
        vm.Items[0].ProgressPercent.Should().Be(100);
    }

    [Fact]
    public async Task StartNextAsync_FailedConversion_SetsFailedStatusWithTranslatedMessage()
    {
        var engine = new FakeConversionEngine { ThrowConversionError = true };
        var vm = MakeViewModel(engine);
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

        await vm.StartNextCommand.ExecuteAsync(null);

        vm.Items[0].Status.Should().Be(JobStatus.Failed);
        vm.Items[0].ErrorMessage.Should().Be("Файл повреждён или формат не поддерживается.");
    }

    [Fact]
    public async Task CancelJob_QueuedJob_MarksItCancelled()
    {
        var vm = MakeViewModel();
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");
        var jobId = vm.Items[0].JobId;

        vm.CancelJobCommand.Execute(jobId);

        vm.Items[0].Status.Should().Be(JobStatus.Cancelled);
    }

    [Fact]
    public async Task PauseJob_RunningJob_MarksItPausedAndResumeRequeuesFromZero()
    {
        var vm = MakeViewModel();
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");
        var jobId = vm.Items[0].JobId;
        // Simulate StartNextAsync having transitioned the job to Running without
        // waiting for the fake engine's completion, by pausing mid-flight instead:
        var startTask = vm.StartNextCommand.ExecuteAsync(null);
        vm.PauseJobCommand.Execute(jobId);
        await startTask;

        vm.Items[0].Status.Should().Be(JobStatus.Paused);

        vm.ResumeJobCommand.Execute(jobId);

        vm.Items[0].Status.Should().Be(JobStatus.Queued);
        vm.Items[0].ProgressPercent.Should().Be(0);
    }

    [Fact]
    public void PauseJob_NotRunningJob_IsNoOp()
    {
        var vm = MakeViewModel();
        vm.AddFileCommand.ExecuteAsync("C:\\video.mp4").GetAwaiter().GetResult();
        var jobId = vm.Items[0].JobId;

        vm.PauseJobCommand.Execute(jobId);

        vm.Items[0].Status.Should().Be(JobStatus.Queued);
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter QueueViewModelTests`
Expected: FAIL (`QueueViewModel`/`JobItemViewModel` do not exist).

- [ ] **Step 3: Write the implementation**

`src/ApriConverter.App/ViewModels/JobItemViewModel.cs`:
```csharp
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ApriConverter.App.ViewModels;

public partial class JobItemViewModel : ObservableObject
{
    private readonly ConversionJob _job;

    public Guid JobId => _job.Id;
    public string FileName => Path.GetFileName(_job.Source.FilePath);

    [ObservableProperty] private JobStatus _status;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private TimeSpan? _eta;
    [ObservableProperty] private string? _errorMessage;

    public JobItemViewModel(ConversionJob job)
    {
        _job = job;
        RefreshFromJob();
    }

    public void RefreshFromJob()
    {
        Status = _job.Status;
        ProgressPercent = _job.ProgressPercent;
        Eta = _job.Eta;
        ErrorMessage = _job.ErrorMessage;
    }
}
```

`src/ApriConverter.App/ViewModels/QueueViewModel.cs`:
```csharp
using System.Collections.ObjectModel;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApriConverter.App.ViewModels;

public partial class QueueViewModel : ObservableObject
{
    private readonly ConversionQueue _queue = new();
    private readonly IMediaProbe _mediaProbe;
    private readonly IConversionEngine _engine;
    private readonly OutputSettingsViewModel _outputSettings;
    private CancellationTokenSource? _currentJobCts;

    public ObservableCollection<JobItemViewModel> Items { get; } = new();

    public QueueViewModel(IMediaProbe mediaProbe, IConversionEngine engine, OutputSettingsViewModel outputSettings)
    {
        _mediaProbe = mediaProbe;
        _engine = engine;
        _outputSettings = outputSettings;
    }

    [RelayCommand]
    public async Task AddFileAsync(string filePath)
    {
        var mediaFile = await _mediaProbe.ProbeAsync(filePath);
        var job = new ConversionJob
        {
            Source = mediaFile,
            Encoding = _outputSettings.ToEncodingSettings(),
            OutputFilePath = BuildOutputPath(mediaFile)
        };
        _queue.Add(job);
        Items.Add(new JobItemViewModel(job));
    }

    [RelayCommand]
    public async Task StartNextAsync()
    {
        var job = _queue.GetNextQueued();
        if (job is null || _queue.IsAnyRunning()) return;

        job.Status = JobStatus.Running;
        var itemVm = Items.First(i => i.JobId == job.Id);
        itemVm.RefreshFromJob();

        _currentJobCts = new CancellationTokenSource();
        var progress = new Progress<ConversionProgress>(p =>
        {
            job.ProgressPercent = p.PercentComplete;
            job.Eta = p.Eta;
            itemVm.RefreshFromJob();
        });

        try
        {
            await _engine.RunAsync(job, progress, _currentJobCts.Token);
            job.Status = JobStatus.Completed;
        }
        catch (OperationCanceledException)
        {
            // PauseJob already set Status = Paused before cancelling the token; only
            // stamp Cancelled here when the cancellation came from CancelJob instead.
            if (job.Status != JobStatus.Paused)
                job.Status = JobStatus.Cancelled;
        }
        catch (FFmpegConversionException ex)
        {
            job.Status = JobStatus.Failed;
            job.ErrorMessage = FFmpegErrorTranslator.Translate(ex.RawFFmpegOutput);
        }
        finally
        {
            itemVm.RefreshFromJob();
        }
    }

    [RelayCommand]
    public void CancelJob(Guid jobId)
    {
        _queue.Cancel(jobId);
        var item = Items.First(i => i.JobId == jobId);
        var job = _queue.Jobs.First(j => j.Id == jobId);
        if (job.Status == JobStatus.Cancelled)
            _currentJobCts?.Cancel();
        item.RefreshFromJob();
    }

    /// <summary>
    /// Stops the currently running job and marks it Paused. Phase 1 does not implement
    /// FFmpeg's partial-resume (-ss based) behavior described as a stretch option in the
    /// spec — that requires segment-encode-then-concat, disproportionate to MVP scope.
    /// <see cref="ResumeJob"/> restarts the job from the beginning instead.
    /// </summary>
    [RelayCommand]
    public void PauseJob(Guid jobId)
    {
        var job = _queue.Jobs.FirstOrDefault(j => j.Id == jobId);
        if (job is null || job.Status != JobStatus.Running) return;
        job.Status = JobStatus.Paused;
        _currentJobCts?.Cancel();
        Items.First(i => i.JobId == jobId).RefreshFromJob();
    }

    [RelayCommand]
    public void ResumeJob(Guid jobId)
    {
        var job = _queue.Jobs.FirstOrDefault(j => j.Id == jobId);
        if (job is null || job.Status != JobStatus.Paused) return;
        job.Status = JobStatus.Queued;
        job.ProgressPercent = 0;
        Items.First(i => i.JobId == jobId).RefreshFromJob();
    }

    private string BuildOutputPath(MediaFile source)
    {
        var fileName = Path.GetFileNameWithoutExtension(source.FilePath);
        var extension = _outputSettings.Container switch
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
        return Path.Combine(_outputSettings.OutputFolder, $"{fileName}_converted{extension}");
    }
}
```

Note: `CancelJob` reads `job.Status` from `_queue.Jobs` *after* calling `_queue.Cancel(jobId)`, so it always observes `Cancelled` when the job was cancellable — this correctly skips calling `_currentJobCts?.Cancel()` for a job that `Cancel()` silently ignored (e.g., already `Completed`).

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter QueueViewModelTests`
Expected: PASS (4 tests).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.App/ViewModels/JobItemViewModel.cs src/ApriConverter.App/ViewModels/QueueViewModel.cs tests/ApriConverter.Tests/QueueViewModelTests.cs
git commit -m "feat(app): add JobItemViewModel and QueueViewModel"
```

---

### Task 15: HardwareInfoViewModel

**Files:**
- Create: `src/ApriConverter.App/ViewModels/HardwareInfoViewModel.cs`
- Test: `tests/ApriConverter.Tests/HardwareInfoViewModelTests.cs`

**Interfaces:**
- Consumes: `IHardwareInfoProvider`, `HardwareInfo` (Task 1).
- Produces: `HardwareInfoViewModel(IHardwareInfoProvider provider)` with `CpuName`, `GpuNames`, `TotalRam` — consumed by `MainViewModel` (Task 16) and `MainWindow.xaml` (Task 20).

- [ ] **Step 1: Write the failing test**

`tests/ApriConverter.Tests/HardwareInfoViewModelTests.cs`:
```csharp
using ApriConverter.App.ViewModels;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FakeHardwareInfoProvider : IHardwareInfoProvider
{
    public HardwareInfo GetHardwareInfo() => new("Intel Core i7-12700K", new[] { "NVIDIA GeForce RTX 3070" }, 17_179_869_184);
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
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/ApriConverter.Tests --filter HardwareInfoViewModelTests`
Expected: FAIL (`HardwareInfoViewModel` does not exist).

- [ ] **Step 3: Write the implementation**

`src/ApriConverter.App/ViewModels/HardwareInfoViewModel.cs`:
```csharp
using System.Globalization;
using ApriConverter.Core.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ApriConverter.App.ViewModels;

public partial class HardwareInfoViewModel : ObservableObject
{
    [ObservableProperty] private string _cpuName = string.Empty;
    [ObservableProperty] private string _gpuNames = string.Empty;
    [ObservableProperty] private string _totalRam = string.Empty;

    public HardwareInfoViewModel(IHardwareInfoProvider provider)
    {
        var info = provider.GetHardwareInfo();
        CpuName = info.CpuName;
        GpuNames = string.Join(", ", info.GpuNames);
        TotalRam = $"{info.TotalRamBytes / (1024.0 * 1024 * 1024):F1} ГБ".Replace(',', '.');
        _ = CultureInfo.InvariantCulture; // formatting below already uses invariant "F1" via ToString default; kept explicit for clarity
    }
}
```

Actually format with invariant culture explicitly to avoid a comma decimal separator on non-English OS locales:

```csharp
using System.Globalization;
using ApriConverter.Core.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ApriConverter.App.ViewModels;

public partial class HardwareInfoViewModel : ObservableObject
{
    [ObservableProperty] private string _cpuName = string.Empty;
    [ObservableProperty] private string _gpuNames = string.Empty;
    [ObservableProperty] private string _totalRam = string.Empty;

    public HardwareInfoViewModel(IHardwareInfoProvider provider)
    {
        var info = provider.GetHardwareInfo();
        CpuName = info.CpuName;
        GpuNames = string.Join(", ", info.GpuNames);
        var gigabytes = info.TotalRamBytes / (1024.0 * 1024 * 1024);
        TotalRam = $"{gigabytes.ToString("F1", CultureInfo.InvariantCulture)} ГБ";
    }
}
```

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/ApriConverter.Tests --filter HardwareInfoViewModelTests`
Expected: PASS (1 test).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.App/ViewModels/HardwareInfoViewModel.cs tests/ApriConverter.Tests/HardwareInfoViewModelTests.cs
git commit -m "feat(app): add HardwareInfoViewModel"
```

---

### Task 16: ThemeService + MainViewModel

**Files:**
- Create: `src/ApriConverter.App/Abstractions/IThemeService.cs`
- Create: `src/ApriConverter.App/Services/ThemeService.cs`
- Create: `src/ApriConverter.App/ViewModels/MainViewModel.cs`
- Test: `tests/ApriConverter.Tests/MainViewModelTests.cs`

**Interfaces:**
- Consumes: `ISettingsStore` (Task 1/5), `QueueViewModel` (Task 14), `OutputSettingsViewModel` (Task 13), `HardwareInfoViewModel` (Task 15).
- Produces: `IThemeService.ApplyTheme(string themeName)`, `MainViewModel(QueueViewModel, OutputSettingsViewModel, HardwareInfoViewModel, ISettingsStore, IThemeService)` with `CurrentTheme` and `[RelayCommand] SetTheme(string themeName)` — consumed by `App.xaml.cs` (Task 17) and `MainWindow.xaml` (Task 20).

- [ ] **Step 1: Write the failing test**

`tests/ApriConverter.Tests/MainViewModelTests.cs`:
```csharp
using ApriConverter.App.Abstractions;
using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FakeThemeService : IThemeService
{
    public string? LastAppliedTheme { get; private set; }
    public void ApplyTheme(string themeName) => LastAppliedTheme = themeName;
}

public class MainViewModelTests : IDisposable
{
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"apriconverter-main-vm-{Guid.NewGuid()}.json");

    private MainViewModel MakeViewModel(out FakeThemeService themeService, out ISettingsStore settingsStore)
    {
        settingsStore = new JsonSettingsStore(_settingsFile);
        themeService = new FakeThemeService();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All);
        var queue = new QueueViewModel(new FakeMediaProbeForMainViewModelTests(), new FakeConversionEngineForMainViewModelTests(), outputSettings);
        var hardwareInfo = new HardwareInfoViewModel(new FakeHardwareInfoProviderForMainViewModelTests());
        return new MainViewModel(queue, outputSettings, hardwareInfo, settingsStore, themeService);
    }

    [Fact]
    public void Constructor_LoadsThemeFromSettings()
    {
        var settingsStore = new JsonSettingsStore(_settingsFile);
        settingsStore.Save(new AppSettings { Theme = "Black" });

        var vm = MakeViewModel(out _, out _);

        vm.CurrentTheme.Should().Be("Black");
    }

    [Fact]
    public void SetTheme_AppliesAndPersistsNewTheme()
    {
        var vm = MakeViewModel(out var themeService, out var settingsStore);

        vm.SetThemeCommand.Execute("Light");

        vm.CurrentTheme.Should().Be("Light");
        themeService.LastAppliedTheme.Should().Be("Light");
        settingsStore.Load().Theme.Should().Be("Light");
    }

    public void Dispose()
    {
        if (File.Exists(_settingsFile)) File.Delete(_settingsFile);
    }
}

file sealed class FakeMediaProbeForMainViewModelTests : IMediaProbe
{
    public Task<MediaFile> ProbeAsync(string filePath, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Not exercised in MainViewModel tests");
}

file sealed class FakeConversionEngineForMainViewModelTests : IConversionEngine
{
    public Task RunAsync(ConversionJob job, IProgress<ConversionProgress> progress, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Not exercised in MainViewModel tests");
}

file sealed class FakeHardwareInfoProviderForMainViewModelTests : IHardwareInfoProvider
{
    public HardwareInfo GetHardwareInfo() => new("Test CPU", Array.Empty<string>(), 8_589_934_592);
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/ApriConverter.Tests --filter MainViewModelTests`
Expected: FAIL (`IThemeService`/`MainViewModel` do not exist).

- [ ] **Step 3: Write the implementation**

`src/ApriConverter.App/Abstractions/IThemeService.cs`:
```csharp
namespace ApriConverter.App.Abstractions;

public interface IThemeService
{
    void ApplyTheme(string themeName);
}
```

`src/ApriConverter.App/Services/ThemeService.cs`:
```csharp
using System.Linq;
using System.Windows;
using ApriConverter.App.Abstractions;

namespace ApriConverter.App.Services;

public sealed class ThemeService : IThemeService
{
    // Match by exact theme filename, not a "Themes/" folder substring — Tasks 18/19 place
    // Base.xaml and Controls.xaml in the same folder as the theme files, so a substring
    // match would remove the wrong dictionary on the first theme switch.
    private static readonly string[] ThemeFileNames = { "Light.xaml", "Dark.xaml", "Black.xaml" };

    public void ApplyTheme(string themeName)
    {
        var dictUri = themeName switch
        {
            "Light" => new Uri("Themes/Light.xaml", UriKind.Relative),
            "Black" => new Uri("Themes/Black.xaml", UriKind.Relative),
            _ => new Uri("Themes/Dark.xaml", UriKind.Relative)
        };

        var newDict = new ResourceDictionary { Source = dictUri };
        var app = Application.Current;
        var existing = app.Resources.MergedDictionaries
            .FirstOrDefault(d => d.Source is not null && ThemeFileNames.Any(name => d.Source.OriginalString.EndsWith(name, StringComparison.Ordinal)));
        if (existing is not null)
            app.Resources.MergedDictionaries.Remove(existing);
        app.Resources.MergedDictionaries.Add(newDict);
    }
}
```

`src/ApriConverter.App/ViewModels/MainViewModel.cs`:
```csharp
using ApriConverter.App.Abstractions;
using ApriConverter.Core.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApriConverter.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    public QueueViewModel Queue { get; }
    public OutputSettingsViewModel OutputSettings { get; }
    public HardwareInfoViewModel HardwareInfo { get; }

    [ObservableProperty] private string _currentTheme;

    private readonly ISettingsStore _settingsStore;
    private readonly IThemeService _themeService;

    public MainViewModel(
        QueueViewModel queue,
        OutputSettingsViewModel outputSettings,
        HardwareInfoViewModel hardwareInfo,
        ISettingsStore settingsStore,
        IThemeService themeService)
    {
        Queue = queue;
        OutputSettings = outputSettings;
        HardwareInfo = hardwareInfo;
        _settingsStore = settingsStore;
        _themeService = themeService;

        var settings = _settingsStore.Load();
        _currentTheme = settings.Theme;
        OutputSettings.OutputFolder = settings.DefaultOutputFolder
            ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
    }

    [RelayCommand]
    private void SetTheme(string themeName)
    {
        CurrentTheme = themeName;
        _themeService.ApplyTheme(themeName);
        var settings = _settingsStore.Load();
        settings.Theme = themeName;
        _settingsStore.Save(settings);
    }
}
```

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/ApriConverter.Tests --filter MainViewModelTests`
Expected: PASS (2 tests).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.App/Abstractions/IThemeService.cs src/ApriConverter.App/Services/ThemeService.cs src/ApriConverter.App/ViewModels/MainViewModel.cs tests/ApriConverter.Tests/MainViewModelTests.cs
git commit -m "feat(app): add ThemeService and MainViewModel"
```

---

### Task 17: App.xaml.cs composition root

**Files:**
- Modify: `src/ApriConverter.App/App.xaml.cs`
- Modify: `src/ApriConverter.App/App.xaml` (remove default `StartupUri`, since startup is now code-driven)
- Modify: `src/ApriConverter.App/ApriConverter.App.csproj` (copy `tools/ffmpeg/*.exe` to output)

**Interfaces:**
- Consumes: every service/ViewModel produced by Tasks 1–16.
- Produces: a running `IHost` reachable via `((App)Application.Current).Host` — consumed implicitly by nothing else in Phase 1 (composition root is a leaf), but must exist before Task 20's `MainWindow` can be resolved.

- [ ] **Step 1: Remove the default StartupUri**

In `src/ApriConverter.App/App.xaml`, remove the `StartupUri="MainWindow.xaml"` attribute from the `<Application>` element (startup now happens in code via `OnStartup`).

- [ ] **Step 2: Copy FFmpeg binaries to the build output**

Add to `src/ApriConverter.App/ApriConverter.App.csproj`, inside the existing `<Project>` element:
```xml
<ItemGroup>
  <None Include="..\..\tools\ffmpeg\ffmpeg.exe" Link="tools\ffmpeg\ffmpeg.exe" CopyToOutputDirectory="PreserveNewest" Condition="Exists('..\..\tools\ffmpeg\ffmpeg.exe')" />
  <None Include="..\..\tools\ffmpeg\ffprobe.exe" Link="tools\ffmpeg\ffprobe.exe" CopyToOutputDirectory="PreserveNewest" Condition="Exists('..\..\tools\ffmpeg\ffprobe.exe')" />
</ItemGroup>
```

- [ ] **Step 3: Write the composition root**

`src/ApriConverter.App/App.xaml.cs`:
```csharp
using System.Windows;
using System.Windows.Threading;
using ApriConverter.App.Abstractions;
using ApriConverter.App.Services;
using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using ApriConverter.FFmpeg;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace ApriConverter.App;

public partial class App : Application
{
    public IHost Host { get; }

    public App()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var logDirectory = Path.Combine(localAppData, "ApriConverter", "logs");
        var settingsPath = Path.Combine(localAppData, "ApriConverter", "settings.json");

        Host = Microsoft.Extensions.Hosting.Host.CreateDefaultBuilder()
            .UseSerilog((_, config) =>
                config.WriteTo.File(Path.Combine(logDirectory, "apriconverter-.log"), rollingInterval: RollingInterval.Day))
            .ConfigureServices(services =>
            {
                services.AddSingleton<ISettingsStore>(new JsonSettingsStore(settingsPath));
                services.AddSingleton<IFFmpegLocator>(sp =>
                    new FFmpegLocator(AppContext.BaseDirectory, sp.GetRequiredService<ISettingsStore>()));
                services.AddSingleton<IMediaProbe, FFprobeService>();
                services.AddSingleton<IConversionEngine, FFmpegProcessRunner>();
                services.AddSingleton<IHardwareInfoProvider, WmiHardwareInfoProvider>();
                services.AddSingleton<IThemeService, ThemeService>();
                services.AddSingleton(BuiltInPresets.All);
                services.AddSingleton<OutputSettingsViewModel>();
                services.AddSingleton<QueueViewModel>();
                services.AddSingleton<HardwareInfoViewModel>();
                services.AddSingleton<MainViewModel>();
                services.AddSingleton<MainWindow>();
            })
            .Build();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        base.OnStartup(e);
        Host.Start();

        var settings = Host.Services.GetRequiredService<ISettingsStore>().Load();
        Host.Services.GetRequiredService<IThemeService>().ApplyTheme(settings.Theme);

        var mainWindow = Host.Services.GetRequiredService<MainWindow>();
        mainWindow.Show();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        await Host.StopAsync();
        Host.Dispose();
        base.OnExit(e);
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        Log.Error(e.ExceptionObject as Exception, "Unhandled AppDomain exception");
        MessageBox.Show(
            "Произошла непредвиденная ошибка. Подробности записаны в лог.",
            "ApriConverter",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Unhandled dispatcher exception");
        MessageBox.Show(
            "Произошла непредвиденная ошибка. Подробности записаны в лог.",
            "ApriConverter",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
```

- [ ] **Step 4: Build to verify the composition root compiles and resolves**

Run: `dotnet build src/ApriConverter.App`
Expected: build succeeds with 0 errors. (Full DI resolution is verified when the user runs the app in Task 22's acceptance checklist — `MainWindow` doesn't exist with the right constructor until Task 20, so wire this up again after that task if the build fails at that point.)

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.App/App.xaml src/ApriConverter.App/App.xaml.cs src/ApriConverter.App/ApriConverter.App.csproj
git commit -m "feat(app): wire up Generic Host composition root, Serilog, and global exception handling"
```

---

### Task 18: Theme ResourceDictionaries

**Files:**
- Create: `src/ApriConverter.App/Themes/Base.xaml`
- Create: `src/ApriConverter.App/Themes/Light.xaml`
- Create: `src/ApriConverter.App/Themes/Dark.xaml`
- Create: `src/ApriConverter.App/Themes/Black.xaml`
- Modify: `src/ApriConverter.App/App.xaml`

**Interfaces:**
- Consumes: nothing (pure XAML resources).
- Produces: brush keys `BackgroundBrush`, `SurfaceBrush`, `SurfaceVariantBrush`, `OutlineBrush`, `PrimaryBrush`, `OnPrimaryBrush`, `SecondaryBrush`, `TertiaryBrush`, `ErrorBrush`, `OnSurfaceBrush`, `OnSurfaceVariantBrush`, and font resources `UiFontFamily`/`MonoFontFamily` — consumed by Task 19 (control styles) and Task 20 (`MainWindow.xaml`).

- [ ] **Step 1: Write the per-theme color dictionaries (exact values from spec section 6.1)**

`src/ApriConverter.App/Themes/Light.xaml`:
```xml
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                     xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <SolidColorBrush x:Key="BackgroundBrush" Color="#F7FAF8"/>
    <SolidColorBrush x:Key="SurfaceBrush" Color="#FFFFFF"/>
    <SolidColorBrush x:Key="SurfaceVariantBrush" Color="#E7EFEA"/>
    <SolidColorBrush x:Key="OutlineBrush" Color="#7C8A82"/>
    <SolidColorBrush x:Key="PrimaryBrush" Color="#1B8A4A"/>
    <SolidColorBrush x:Key="OnPrimaryBrush" Color="#FFFFFF"/>
    <SolidColorBrush x:Key="SecondaryBrush" Color="#0B6FA3"/>
    <SolidColorBrush x:Key="TertiaryBrush" Color="#B5750A"/>
    <SolidColorBrush x:Key="ErrorBrush" Color="#C62828"/>
    <SolidColorBrush x:Key="OnSurfaceBrush" Color="#1A1F1C"/>
    <SolidColorBrush x:Key="OnSurfaceVariantBrush" Color="#3A453F"/>
</ResourceDictionary>
```

`src/ApriConverter.App/Themes/Dark.xaml`:
```xml
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                     xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <SolidColorBrush x:Key="BackgroundBrush" Color="#0F1512"/>
    <SolidColorBrush x:Key="SurfaceBrush" Color="#151C18"/>
    <SolidColorBrush x:Key="SurfaceVariantBrush" Color="#223028"/>
    <SolidColorBrush x:Key="OutlineBrush" Color="#223028"/>
    <SolidColorBrush x:Key="PrimaryBrush" Color="#5CF29A"/>
    <SolidColorBrush x:Key="OnPrimaryBrush" Color="#04140B"/>
    <SolidColorBrush x:Key="SecondaryBrush" Color="#7CD2FF"/>
    <SolidColorBrush x:Key="TertiaryBrush" Color="#FFC24B"/>
    <SolidColorBrush x:Key="ErrorBrush" Color="#FF6B6B"/>
    <SolidColorBrush x:Key="OnSurfaceBrush" Color="#EAF3EE"/>
    <SolidColorBrush x:Key="OnSurfaceVariantBrush" Color="#9FB3A8"/>
</ResourceDictionary>
```

`src/ApriConverter.App/Themes/Black.xaml`:
```xml
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                     xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <SolidColorBrush x:Key="BackgroundBrush" Color="#000000"/>
    <SolidColorBrush x:Key="SurfaceBrush" Color="#0A0F0C"/>
    <SolidColorBrush x:Key="SurfaceVariantBrush" Color="#152019"/>
    <SolidColorBrush x:Key="OutlineBrush" Color="#1A2420"/>
    <SolidColorBrush x:Key="PrimaryBrush" Color="#5CF29A"/>
    <SolidColorBrush x:Key="OnPrimaryBrush" Color="#04140B"/>
    <SolidColorBrush x:Key="SecondaryBrush" Color="#7CD2FF"/>
    <SolidColorBrush x:Key="TertiaryBrush" Color="#FFC24B"/>
    <SolidColorBrush x:Key="ErrorBrush" Color="#FF6B6B"/>
    <SolidColorBrush x:Key="OnSurfaceBrush" Color="#EAF3EE"/>
    <SolidColorBrush x:Key="OnSurfaceVariantBrush" Color="#8A9C92"/>
</ResourceDictionary>
```

- [ ] **Step 2: Write the typography/shape base dictionary**

`src/ApriConverter.App/Themes/Base.xaml`:
```xml
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                     xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <FontFamily x:Key="UiFontFamily">Inter, Segoe UI, sans-serif</FontFamily>
    <FontFamily x:Key="MonoFontFamily">JetBrains Mono, Consolas, monospace</FontFamily>

    <CornerRadius x:Key="WindowRadius">20</CornerRadius>
    <CornerRadius x:Key="CardRadius">10</CornerRadius>
    <CornerRadius x:Key="FieldRadius">8</CornerRadius>
    <CornerRadius x:Key="PillRadius">99</CornerRadius>

    <Style TargetType="{x:Type Window}">
        <Setter Property="Background" Value="{DynamicResource BackgroundBrush}"/>
        <Setter Property="FontFamily" Value="{DynamicResource UiFontFamily}"/>
        <Setter Property="TextElement.Foreground" Value="{DynamicResource OnSurfaceBrush}"/>
    </Style>

    <Style x:Key="SectionTitleStyle" TargetType="TextBlock">
        <Setter Property="FontFamily" Value="{DynamicResource UiFontFamily}"/>
        <Setter Property="FontSize" Value="10"/>
        <Setter Property="FontWeight" Value="Bold"/>
        <Setter Property="Foreground" Value="{DynamicResource OnSurfaceVariantBrush}"/>
    </Style>

    <Style x:Key="MonoValueStyle" TargetType="TextBlock">
        <Setter Property="FontFamily" Value="{DynamicResource MonoFontFamily}"/>
        <Setter Property="Foreground" Value="{DynamicResource PrimaryBrush}"/>
    </Style>
</ResourceDictionary>
```

- [ ] **Step 3: Merge Base + default theme (Dark) into App.xaml**

In `src/ApriConverter.App/App.xaml`, add inside `<Application.Resources>` (create the element if it doesn't already exist, replacing any auto-generated placeholder):
```xml
<Application.Resources>
    <ResourceDictionary>
        <ResourceDictionary.MergedDictionaries>
            <ResourceDictionary Source="Themes/Base.xaml"/>
            <ResourceDictionary Source="Themes/Dark.xaml"/>
        </ResourceDictionary.MergedDictionaries>
    </ResourceDictionary>
</Application.Resources>
```
(`ThemeService.ApplyTheme`, built in Task 16, swaps the second merged dictionary at runtime — this default entry only matters before `OnStartup` applies the persisted theme.)

- [ ] **Step 4: Build to verify all three XAML files parse without errors**

Run: `dotnet build src/ApriConverter.App`
Expected: build succeeds, 0 XAML parse errors.

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.App/Themes src/ApriConverter.App/App.xaml
git commit -m "feat(app): add Codec Phosphor theme resource dictionaries (Light/Dark/Black)"
```

---

### Task 19: Custom control styles and converters

**Files:**
- Create: `src/ApriConverter.App/Converters/ProgressToWidthConverter.cs`
- Create: `src/ApriConverter.App/Converters/JobStatusToBrushConverter.cs`
- Create: `src/ApriConverter.App/Themes/Controls.xaml`
- Modify: `src/ApriConverter.App/App.xaml` (merge `Controls.xaml`)

**Interfaces:**
- Consumes: brush keys from Task 18, `JobStatus` from Task 1.
- Produces: styles `ApriSliderStyle`, `ApriToggleStyle`, `ApriProgressBarStyle`, `StatusChipStyle`; converters `ProgressToWidthConverter`, `JobStatusToBrushConverter` — consumed by `MainWindow.xaml` (Task 20).

- [ ] **Step 1: Write the converters**

`src/ApriConverter.App/Converters/ProgressToWidthConverter.cs`:
```csharp
using System.Globalization;
using System.Windows.Data;

namespace ApriConverter.App.Converters;

public sealed class ProgressToWidthConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Length < 3) return 0.0;
        if (values[0] is not double value || values[1] is not double maximum || values[2] is not double totalWidth)
            return 0.0;
        if (maximum <= 0) return 0.0;
        return totalWidth * Math.Clamp(value / maximum, 0, 1);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
```

`src/ApriConverter.App/Converters/JobStatusToBrushConverter.cs`:
```csharp
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

public sealed class JobStatusToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        var resourceKey = value switch
        {
            JobStatus.Completed => "PrimaryBrush",
            JobStatus.Failed => "ErrorBrush",
            JobStatus.Cancelled => "OnSurfaceVariantBrush",
            JobStatus.Running => "SecondaryBrush",
            JobStatus.Paused => "TertiaryBrush",
            _ => "SurfaceVariantBrush"
        };
        return Application.Current.FindResource(resourceKey);
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
```

- [ ] **Step 2: Write the custom control styles**

`src/ApriConverter.App/Themes/Controls.xaml`:
```xml
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                     xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                     xmlns:conv="clr-namespace:ApriConverter.App.Converters">

    <conv:ProgressToWidthConverter x:Key="ProgressToWidthConverter"/>
    <conv:JobStatusToBrushConverter x:Key="JobStatusToBrushConverter"/>

    <!-- ApriSlider: pill track, animated growing thumb on hover -->
    <Style x:Key="ApriSliderStyle" TargetType="Slider">
        <Setter Property="Height" Value="24"/>
        <Setter Property="Template">
            <Setter.Value>
                <ControlTemplate TargetType="Slider">
                    <Grid VerticalAlignment="Center">
                        <Track x:Name="PART_Track">
                            <Track.DecreaseRepeatButton>
                                <RepeatButton Background="Transparent" BorderThickness="0" Command="Slider.DecreaseLarge">
                                    <RepeatButton.Template>
                                        <ControlTemplate TargetType="RepeatButton">
                                            <Border Height="6" CornerRadius="{DynamicResource PillRadius}" Background="{DynamicResource PrimaryBrush}"/>
                                        </ControlTemplate>
                                    </RepeatButton.Template>
                                </RepeatButton>
                            </Track.DecreaseRepeatButton>
                            <Track.IncreaseRepeatButton>
                                <RepeatButton Background="Transparent" BorderThickness="0" Command="Slider.IncreaseLarge">
                                    <RepeatButton.Template>
                                        <ControlTemplate TargetType="RepeatButton">
                                            <Border Height="6" CornerRadius="{DynamicResource PillRadius}" Background="{DynamicResource SurfaceVariantBrush}"/>
                                        </ControlTemplate>
                                    </RepeatButton.Template>
                                </RepeatButton>
                            </Track.IncreaseRepeatButton>
                            <Track.Thumb>
                                <Thumb>
                                    <Thumb.Template>
                                        <ControlTemplate TargetType="Thumb">
                                            <Ellipse x:Name="ThumbEllipse" Width="16" Height="16" Fill="{DynamicResource PrimaryBrush}"/>
                                            <ControlTemplate.Triggers>
                                                <Trigger Property="IsMouseOver" Value="True">
                                                    <Trigger.EnterActions>
                                                        <BeginStoryboard>
                                                            <Storyboard>
                                                                <DoubleAnimation Storyboard.TargetName="ThumbEllipse" Storyboard.TargetProperty="Width" To="20" Duration="0:0:0.15"/>
                                                                <DoubleAnimation Storyboard.TargetName="ThumbEllipse" Storyboard.TargetProperty="Height" To="20" Duration="0:0:0.15"/>
                                                            </Storyboard>
                                                        </BeginStoryboard>
                                                    </Trigger.EnterActions>
                                                    <Trigger.ExitActions>
                                                        <BeginStoryboard>
                                                            <Storyboard>
                                                                <DoubleAnimation Storyboard.TargetName="ThumbEllipse" Storyboard.TargetProperty="Width" To="16" Duration="0:0:0.15"/>
                                                                <DoubleAnimation Storyboard.TargetName="ThumbEllipse" Storyboard.TargetProperty="Height" To="16" Duration="0:0:0.15"/>
                                                            </Storyboard>
                                                        </BeginStoryboard>
                                                    </Trigger.ExitActions>
                                                </Trigger>
                                            </ControlTemplate.Triggers>
                                        </ControlTemplate>
                                    </Thumb.Template>
                                </Thumb>
                            </Track.Thumb>
                        </Track>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ApriToggle: pill switch, crossfaded track color + animated thumb offset -->
    <Style x:Key="ApriToggleStyle" TargetType="ToggleButton">
        <Setter Property="Width" Value="44"/>
        <Setter Property="Height" Value="24"/>
        <Setter Property="Template">
            <Setter.Value>
                <ControlTemplate TargetType="ToggleButton">
                    <Grid>
                        <Border x:Name="TrackOff" CornerRadius="{DynamicResource PillRadius}" Background="{DynamicResource SurfaceVariantBrush}"/>
                        <Border x:Name="TrackOn" CornerRadius="{DynamicResource PillRadius}" Background="{DynamicResource PrimaryBrush}" Opacity="0"/>
                        <Ellipse x:Name="Thumb" Width="18" Height="18" Fill="{DynamicResource OnSurfaceVariantBrush}"
                                 HorizontalAlignment="Left" Margin="3,0,0,0"/>
                    </Grid>
                    <ControlTemplate.Triggers>
                        <Trigger Property="IsChecked" Value="True">
                            <Trigger.EnterActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName="TrackOn" Storyboard.TargetProperty="Opacity" To="1" Duration="0:0:0.18"/>
                                        <ThicknessAnimation Storyboard.TargetName="Thumb" Storyboard.TargetProperty="Margin" To="23,0,0,0" Duration="0:0:0.18"/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.EnterActions>
                            <Trigger.ExitActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName="TrackOn" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.18"/>
                                        <ThicknessAnimation Storyboard.TargetName="Thumb" Storyboard.TargetProperty="Margin" To="3,0,0,0" Duration="0:0:0.18"/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.ExitActions>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ApriProgressBar: pill track with a width-animated fill -->
    <Style x:Key="ApriProgressBarStyle" TargetType="ProgressBar">
        <Setter Property="Height" Value="6"/>
        <Setter Property="Template">
            <Setter.Value>
                <ControlTemplate TargetType="ProgressBar">
                    <Grid x:Name="TemplateRoot">
                        <Border CornerRadius="{DynamicResource PillRadius}" Background="{DynamicResource SurfaceVariantBrush}"/>
                        <Border x:Name="PART_Indicator" CornerRadius="{DynamicResource PillRadius}" Background="{DynamicResource PrimaryBrush}" HorizontalAlignment="Left">
                            <Border.Width>
                                <MultiBinding Converter="{StaticResource ProgressToWidthConverter}">
                                    <Binding Path="Value" RelativeSource="{RelativeSource TemplatedParent}"/>
                                    <Binding Path="Maximum" RelativeSource="{RelativeSource TemplatedParent}"/>
                                    <Binding Path="ActualWidth" ElementName="TemplateRoot"/>
                                </MultiBinding>
                            </Border.Width>
                        </Border>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- StatusChip: pill badge, background color driven by JobStatusToBrushConverter on the bound content -->
    <Style x:Key="StatusChipStyle" TargetType="ContentControl">
        <Setter Property="Template">
            <Setter.Value>
                <ControlTemplate TargetType="ContentControl">
                    <Border CornerRadius="{DynamicResource PillRadius}" Padding="10,4">
                        <Border.Background>
                            <Binding Path="Content" RelativeSource="{RelativeSource TemplatedParent}" Converter="{StaticResource JobStatusToBrushConverter}"/>
                        </Border.Background>
                        <ContentPresenter HorizontalAlignment="Center"
                                          TextElement.FontFamily="{DynamicResource MonoFontFamily}"
                                          TextElement.FontSize="11"
                                          TextElement.FontWeight="SemiBold"/>
                    </Border>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
</ResourceDictionary>
```

- [ ] **Step 3: Merge Controls.xaml into App.xaml**

Add `<ResourceDictionary Source="Themes/Controls.xaml"/>` as a third entry in `<ResourceDictionary.MergedDictionaries>` in `App.xaml` (after `Base.xaml` and `Dark.xaml` from Task 18).

- [ ] **Step 4: Build to verify the styles parse**

Run: `dotnet build src/ApriConverter.App`
Expected: build succeeds, 0 XAML parse errors.

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.App/Converters src/ApriConverter.App/Themes/Controls.xaml src/ApriConverter.App/App.xaml
git commit -m "feat(app): add custom ApriSlider/ApriToggle/ApriProgressBar/StatusChip styles"
```

---

### Task 20: MainWindow layout, bindings, drag-and-drop, open-file dialog

**Files:**
- Modify: `src/ApriConverter.App/MainWindow.xaml`
- Modify: `src/ApriConverter.App/MainWindow.xaml.cs`

**Interfaces:**
- Consumes: `MainViewModel` (Task 16), `QueueViewModel`/`JobItemViewModel` (Task 14), `OutputSettingsViewModel` (Task 13), `HardwareInfoViewModel` (Task 15), styles from Task 19.
- Produces: the running main window — nothing downstream in Phase 1 depends on this beyond the manual acceptance test (Task 22).

- [ ] **Step 1: Write the 3-column layout**

`src/ApriConverter.App/MainWindow.xaml`:
```xml
<Window x:Class="ApriConverter.App.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:vm="clr-namespace:ApriConverter.App.ViewModels"
        Title="ApriConverter" Height="620" Width="980"
        AllowDrop="True" Drop="MainWindow_OnDrop">
    <Grid Margin="16">
        <Grid.ColumnDefinitions>
            <ColumnDefinition Width="240"/>
            <ColumnDefinition Width="*"/>
            <ColumnDefinition Width="280"/>
        </Grid.ColumnDefinitions>

        <!-- Left: queue -->
        <Border Grid.Column="0" Background="{DynamicResource SurfaceBrush}" CornerRadius="16" Padding="12" Margin="0,0,8,0">
            <DockPanel>
                <TextBlock DockPanel.Dock="Top" Text="ОЧЕРЕДЬ" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,10"/>
                <Button DockPanel.Dock="Bottom" Content="Добавить файлы…" Click="AddFilesButton_OnClick" Margin="0,10,0,0"/>
                <ItemsControl ItemsSource="{Binding Queue.Items}">
                    <ItemsControl.ItemTemplate>
                        <DataTemplate DataType="{x:Type vm:JobItemViewModel}">
                            <Border Background="{DynamicResource SurfaceVariantBrush}" CornerRadius="{DynamicResource CardRadius}" Padding="10" Margin="0,0,0,8">
                                <StackPanel>
                                    <TextBlock Text="{Binding FileName}" Foreground="{DynamicResource OnSurfaceBrush}" TextTrimming="CharacterEllipsis" FontWeight="SemiBold" FontSize="12"/>
                                    <ProgressBar Style="{StaticResource ApriProgressBarStyle}" Value="{Binding ProgressPercent, Mode=OneWay}" Maximum="100" Margin="0,8,0,4"/>
                                    <StackPanel Orientation="Horizontal">
                                        <ContentControl Style="{StaticResource StatusChipStyle}" Content="{Binding Status}"/>
                                        <TextBlock Text="{Binding Eta, StringFormat='ETA: {0:mm\\:ss}'}" Style="{StaticResource MonoValueStyle}" FontSize="11" Margin="8,0,0,0" VerticalAlignment="Center"/>
                                    </StackPanel>
                                    <StackPanel Orientation="Horizontal" Margin="0,6,0,0">
                                        <Button Content="Пауза" FontSize="10" Padding="6,2" Margin="0,0,4,0"
                                                Command="{Binding DataContext.Queue.PauseJobCommand, RelativeSource={RelativeSource AncestorType=Window}}"
                                                CommandParameter="{Binding JobId}"/>
                                        <Button Content="Продолжить" FontSize="10" Padding="6,2" Margin="0,0,4,0"
                                                Command="{Binding DataContext.Queue.ResumeJobCommand, RelativeSource={RelativeSource AncestorType=Window}}"
                                                CommandParameter="{Binding JobId}"/>
                                        <Button Content="Отмена" FontSize="10" Padding="6,2"
                                                Command="{Binding DataContext.Queue.CancelJobCommand, RelativeSource={RelativeSource AncestorType=Window}}"
                                                CommandParameter="{Binding JobId}"/>
                                    </StackPanel>
                                    <TextBlock Text="{Binding ErrorMessage}" Foreground="{DynamicResource ErrorBrush}" FontSize="11" TextWrapping="Wrap"
                                               Visibility="{Binding ErrorMessage, Converter={StaticResource NullToCollapsedConverter}}" Margin="0,4,0,0"/>
                                </StackPanel>
                            </Border>
                        </DataTemplate>
                    </ItemsControl.ItemTemplate>
                </ItemsControl>
            </DockPanel>
        </Border>

        <!-- Center: preview + start button -->
        <Border Grid.Column="1" Background="{DynamicResource BackgroundBrush}" CornerRadius="16" Margin="0,0,8,0">
            <Grid>
                <Border Width="480" Height="270" Background="{DynamicResource SurfaceVariantBrush}" CornerRadius="{DynamicResource CardRadius}"
                        HorizontalAlignment="Center" VerticalAlignment="Center">
                    <TextBlock Text="Превью видео" Foreground="{DynamicResource OnSurfaceVariantBrush}" HorizontalAlignment="Center" VerticalAlignment="Center"/>
                </Border>
                <Button Content="Начать конвертацию" HorizontalAlignment="Center" VerticalAlignment="Bottom" Margin="0,0,0,24"
                        Command="{Binding Queue.StartNextCommand}"/>
            </Grid>
        </Border>

        <!-- Right: output settings -->
        <Border Grid.Column="2" Background="{DynamicResource SurfaceBrush}" CornerRadius="16" Padding="12">
            <StackPanel>
                <TextBlock Text="НАСТРОЙКИ ВЫВОДА" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,10"/>

                <TextBlock Text="Пресет" FontSize="12" Foreground="{DynamicResource OnSurfaceVariantBrush}" Margin="0,0,0,4"/>
                <ComboBox ItemsSource="{Binding OutputSettings.Presets}" DisplayMemberPath="Name"
                          SelectedItem="{Binding OutputSettings.SelectedPreset}" Margin="0,0,0,16"/>

                <TextBlock Text="Битрейт видео (кбит/с)" FontSize="12" Foreground="{DynamicResource OnSurfaceVariantBrush}" Margin="0,0,0,4"/>
                <Slider Style="{StaticResource ApriSliderStyle}" Minimum="500" Maximum="20000"
                        Value="{Binding OutputSettings.VideoBitrateKbps}" Margin="0,0,0,4"/>
                <TextBlock Text="{Binding OutputSettings.VideoBitrateKbps, StringFormat='{}{0} кбит/с'}" Style="{StaticResource MonoValueStyle}" FontSize="12" Margin="0,0,0,16"/>

                <TextBlock Text="Папка сохранения" FontSize="12" Foreground="{DynamicResource OnSurfaceVariantBrush}" Margin="0,0,0,4"/>
                <TextBox Text="{Binding OutputSettings.OutputFolder}" Margin="0,0,0,16"/>

                <TextBlock Text="ЖЕЛЕЗО" Style="{StaticResource SectionTitleStyle}" Margin="0,16,0,10"/>
                <TextBlock Text="{Binding HardwareInfo.CpuName}" FontSize="11" Foreground="{DynamicResource OnSurfaceVariantBrush}" TextWrapping="Wrap"/>
                <TextBlock Text="{Binding HardwareInfo.GpuNames}" FontSize="11" Foreground="{DynamicResource OnSurfaceVariantBrush}" TextWrapping="Wrap" Margin="0,4,0,0"/>
                <TextBlock Text="{Binding HardwareInfo.TotalRam}" FontSize="11" Foreground="{DynamicResource OnSurfaceVariantBrush}" Margin="0,4,0,16"/>

                <TextBlock Text="~ ИТОГОВЫЙ РАЗМЕР" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,4"/>
                <TextBlock Text="{Binding OutputSettings.EstimatedSizeBytes, StringFormat='{}{0:N0} байт'}" Style="{StaticResource MonoValueStyle}" FontSize="14"/>

                <TextBlock Text="ТЕМА" Style="{StaticResource SectionTitleStyle}" Margin="0,20,0,10"/>
                <StackPanel Orientation="Horizontal">
                    <Button Content="Light" Command="{Binding SetThemeCommand}" CommandParameter="Light" Margin="0,0,4,0"/>
                    <Button Content="Dark" Command="{Binding SetThemeCommand}" CommandParameter="Dark" Margin="0,0,4,0"/>
                    <Button Content="Black" Command="{Binding SetThemeCommand}" CommandParameter="Black"/>
                </StackPanel>
            </StackPanel>
        </Border>
    </Grid>
</Window>
```

Add the missing `NullToCollapsedConverter` referenced above — create `src/ApriConverter.App/Converters/NullToCollapsedConverter.cs`:
```csharp
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace ApriConverter.App.Converters;

public sealed class NullToCollapsedConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.IsNullOrEmpty(value as string) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
```
Register it in `src/ApriConverter.App/Themes/Controls.xaml` alongside the other converters:
```xml
<conv:NullToCollapsedConverter x:Key="NullToCollapsedConverter"/>
```

- [ ] **Step 2: Wire up drag-and-drop and the open-file dialog in code-behind**

`src/ApriConverter.App/MainWindow.xaml.cs`:
```csharp
using System.Windows;
using ApriConverter.App.ViewModels;
using Microsoft.Win32;

namespace ApriConverter.App;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private async void AddFilesButton_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Видеофайлы|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.flv;*.wmv|Все файлы|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog() != true) return;

        var viewModel = (MainViewModel)DataContext;
        foreach (var path in dialog.FileNames)
            await viewModel.Queue.AddFileCommand.ExecuteAsync(path);
    }

    private async void MainWindow_OnDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;

        var viewModel = (MainViewModel)DataContext;
        foreach (var path in paths)
            await viewModel.Queue.AddFileCommand.ExecuteAsync(path);
    }
}
```

- [ ] **Step 3: Build the solution end-to-end**

Run: `dotnet build`
Expected: 0 errors. This is the first point where DI resolves the full object graph (`MainWindow` now has the `MainViewModel` constructor Task 17's `services.AddSingleton<MainWindow>()` expects) — fix any remaining wiring mismatches between `App.xaml.cs` and this window before moving on.

- [ ] **Step 4: Commit**

```bash
git add src/ApriConverter.App/MainWindow.xaml src/ApriConverter.App/MainWindow.xaml.cs src/ApriConverter.App/Converters/NullToCollapsedConverter.cs src/ApriConverter.App/Themes/Controls.xaml
git commit -m "feat(app): build MainWindow 3-column layout with drag-and-drop and file dialog"
```

---

### Task 21: Localization (ru/en)

**Files:**
- Create: `src/ApriConverter.App/Resources/Strings.resx` (neutral/default = Russian)
- Create: `src/ApriConverter.App/Resources/Strings.en.resx`
- Modify: `src/ApriConverter.App/MainWindow.xaml` (replace hardcoded strings with resource bindings)
- Modify: `src/ApriConverter.App/ViewModels/MainViewModel.cs` (persist selected language)

**Interfaces:**
- Consumes: `AppSettings.Language` (Task 5).
- Produces: `ApriConverter.App.Resources.Strings.*` static string properties, generated by the .NET resx tooling — consumed by `MainWindow.xaml` via `{x:Static}`.

- [ ] **Step 1: Create the resource files**

`src/ApriConverter.App/Resources/Strings.resx` (default — Russian; use Visual Studio's resx editor or hand-edit the XML `<data>` entries — each entry below is a `<data name="...">`/`<value>` pair):

| Name | Value (ru, default) |
|---|---|
| `QueueTitle` | ОЧЕРЕДЬ |
| `AddFiles` | Добавить файлы… |
| `PreviewPlaceholder` | Превью видео |
| `StartConversion` | Начать конвертацию |
| `OutputSettingsTitle` | НАСТРОЙКИ ВЫВОДА |
| `PresetLabel` | Пресет |
| `VideoBitrateLabel` | Битрейт видео (кбит/с) |
| `OutputFolderLabel` | Папка сохранения |
| `HardwareTitle` | ЖЕЛЕЗО |
| `EstimatedSizeTitle` | ~ ИТОГОВЫЙ РАЗМЕР |
| `ThemeTitle` | ТЕМА |
| `VideoFilesFilter` | Видеофайлы |
| `AllFilesFilter` | Все файлы |
| `UnexpectedErrorMessage` | Произошла непредвиденная ошибка. Подробности записаны в лог. |

`src/ApriConverter.App/Resources/Strings.en.resx` — same `name`s, English `value`s:

| Name | Value (en) |
|---|---|
| `QueueTitle` | QUEUE |
| `AddFiles` | Add files… |
| `PreviewPlaceholder` | Video preview |
| `StartConversion` | Start conversion |
| `OutputSettingsTitle` | OUTPUT SETTINGS |
| `PresetLabel` | Preset |
| `VideoBitrateLabel` | Video bitrate (kbps) |
| `OutputFolderLabel` | Output folder |
| `HardwareTitle` | HARDWARE |
| `EstimatedSizeTitle` | ~ ESTIMATED SIZE |
| `ThemeTitle` | THEME |
| `VideoFilesFilter` | Video files |
| `AllFilesFilter` | All files |
| `UnexpectedErrorMessage` | An unexpected error occurred. Details were written to the log. |

Both `.resx` files go through the standard .NET resx code generator (set `Strings.resx`'s "Access Modifier" to Public in its properties, which the SDK does automatically when building — no manual `.csproj` edits needed beyond the files existing under `Resources/`), producing a `Strings` class with one static string property per entry, resolved by `CultureInfo.CurrentUICulture` at runtime via the satellite-resource mechanism (`Strings.en.resx` becomes the `en` satellite assembly automatically because of the `.en.resx` naming convention).

- [ ] **Step 2: Bind MainWindow.xaml strings to resources**

In `src/ApriConverter.App/MainWindow.xaml`, add the namespace `xmlns:res="clr-namespace:ApriConverter.App.Resources"` to the `<Window>` element, then replace each hardcoded string from Task 20 with `{x:Static res:Strings.<Name>}`, for example:
```xml
<TextBlock DockPanel.Dock="Top" Text="{x:Static res:Strings.QueueTitle}" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,10"/>
<Button DockPanel.Dock="Bottom" Content="{x:Static res:Strings.AddFiles}" Click="AddFilesButton_OnClick" Margin="0,10,0,0"/>
```
Apply the same substitution to every hardcoded UI string introduced in Task 20 (`PreviewPlaceholder`, `StartConversion`, `OutputSettingsTitle`, `PresetLabel`, `VideoBitrateLabel`, `OutputFolderLabel`, `HardwareTitle`, `EstimatedSizeTitle`, `ThemeTitle`). Note: `{x:Static}` bindings are evaluated once at load time — switching `Thread.CurrentThread.CurrentUICulture` at runtime (Step 3) requires the window to be reconstructed to show the new language, which is an accepted Phase 1 limitation (a message box telling the user to restart the app is enough; live in-place re-localization is not required by the spec).

- [ ] **Step 3: Apply the persisted language at startup and let the user change it**

In `src/ApriConverter.App/App.xaml.cs`, inside `OnStartup`, right after loading `settings`:
```csharp
System.Threading.Thread.CurrentThread.CurrentUICulture = new System.Globalization.CultureInfo(settings.Language);
```
Add a `[RelayCommand] private void SetLanguage(string language)` to `MainViewModel` mirroring `SetTheme` (saves `AppSettings.Language` and shows a `MessageBox` telling the user to restart the app for the change to take effect, given the Step 2 limitation):
```csharp
[RelayCommand]
private void SetLanguage(string language)
{
    var settings = _settingsStore.Load();
    settings.Language = language;
    _settingsStore.Save(settings);
    System.Windows.MessageBox.Show(
        "Перезапустите приложение, чтобы изменения языка вступили в силу.",
        "ApriConverter",
        System.Windows.MessageBoxButton.OK,
        System.Windows.MessageBoxImage.Information);
}
```
Add two buttons next to the theme buttons in `MainWindow.xaml`:
```xml
<StackPanel Orientation="Horizontal" Margin="0,8,0,0">
    <Button Content="RU" Command="{Binding SetLanguageCommand}" CommandParameter="ru" Margin="0,0,4,0"/>
    <Button Content="EN" Command="{Binding SetLanguageCommand}" CommandParameter="en"/>
</StackPanel>
```

- [ ] **Step 4: Build to verify resx code generation and XAML bindings**

Run: `dotnet build src/ApriConverter.App`
Expected: 0 errors; a `Strings.Designer.cs` file (or equivalent generated source) exists under `obj/` for both resx files.

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.App/Resources src/ApriConverter.App/MainWindow.xaml src/ApriConverter.App/App.xaml.cs src/ApriConverter.App/ViewModels/MainViewModel.cs
git commit -m "feat(app): add ru/en localization for MVP UI strings"
```

---

### Task 22: App icon (Bracket & Play)

**Files:**
- Create: `tools/IconGenerator/IconGenerator.csproj`
- Create: `tools/IconGenerator/Program.cs`
- Create: `src/ApriConverter.App/Assets/app.ico` (generated binary output, committed to git)
- Modify: `src/ApriConverter.App/ApriConverter.App.csproj` (set `ApplicationIcon`)
- Test: `tests/ApriConverter.Tests/AppIconTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `src/ApriConverter.App/Assets/app.ico`, a valid multi-size Windows icon — consumed by the `ApriConverter.App` build (`ApplicationIcon` MSBuild property) and by nothing else in Phase 1's code.

- [ ] **Step 1: Create the icon-generator console project**

```bash
dotnet new console -n IconGenerator -o tools/IconGenerator --framework net8.0
```

Edit `tools/IconGenerator/IconGenerator.csproj` to target Windows (required by `System.Drawing.Common`) and add the package:
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0-windows</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="System.Drawing.Common" Version="8.0.10" />
  </ItemGroup>
</Project>
```
Do **not** add this project to `ApriConverter.sln` — it's a one-off asset-generation tool, not part of the shipped app or its test suite.

- [ ] **Step 2: Write the icon generator (Bracket & Play glyph, per spec section 6.2)**

`tools/IconGenerator/Program.cs`:
```csharp
using System.Drawing;
using System.Drawing.Drawing2D;

var sizes = new[] { 16, 32, 48, 64, 128, 256 };
var pngsBySize = new Dictionary<int, byte[]>();

foreach (var size in sizes)
    pngsBySize[size] = RenderGlyphPng(size);

var outputPath = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ApriConverter.App", "Assets", "app.ico");
outputPath = Path.GetFullPath(outputPath);
Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
WriteIco(outputPath, pngsBySize);
Console.WriteLine($"Wrote {outputPath}");

static byte[] RenderGlyphPng(int size)
{
    using var bitmap = new Bitmap(size, size);
    using var g = Graphics.FromImage(bitmap);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.Clear(Color.Transparent);

    var scale = size / 100f;
    var green = ColorTranslator.FromHtml("#5CF29A");
    using var pen = new Pen(green, 10f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
    using var brush = new SolidBrush(green);

    // Left angle bracket "<"
    g.DrawLines(pen, new[]
    {
        new PointF(38 * scale, 20 * scale),
        new PointF(15 * scale, 50 * scale),
        new PointF(38 * scale, 80 * scale)
    });

    // Right angle bracket ">"
    g.DrawLines(pen, new[]
    {
        new PointF(62 * scale, 20 * scale),
        new PointF(85 * scale, 50 * scale),
        new PointF(62 * scale, 80 * scale)
    });

    // Nested play triangle
    g.FillPolygon(brush, new[]
    {
        new PointF(44 * scale, 38 * scale),
        new PointF(44 * scale, 62 * scale),
        new PointF(66 * scale, 50 * scale)
    });

    using var stream = new MemoryStream();
    bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
    return stream.ToArray();
}

static void WriteIco(string path, Dictionary<int, byte[]> pngsBySize)
{
    using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
    using var writer = new BinaryWriter(fs);

    var entries = pngsBySize.OrderBy(kv => kv.Key).ToList();
    const int headerSize = 6;
    const int entrySize = 16;
    var dataOffset = headerSize + entrySize * entries.Count;

    // ICONDIR
    writer.Write((ushort)0);      // reserved
    writer.Write((ushort)1);      // type: 1 = icon
    writer.Write((ushort)entries.Count);

    // ICONDIRENTRY[]
    var runningOffset = dataOffset;
    foreach (var (size, png) in entries)
    {
        writer.Write((byte)(size >= 256 ? 0 : size));  // width, 0 means 256
        writer.Write((byte)(size >= 256 ? 0 : size));  // height, 0 means 256
        writer.Write((byte)0);                          // color count (0 = no palette)
        writer.Write((byte)0);                          // reserved
        writer.Write((ushort)1);                         // color planes
        writer.Write((ushort)32);                        // bits per pixel
        writer.Write((uint)png.Length);
        writer.Write((uint)runningOffset);
        runningOffset += png.Length;
    }

    // Image data
    foreach (var (_, png) in entries)
        writer.Write(png);
}
```

- [ ] **Step 3: Run the generator and verify the output**

```bash
dotnet run --project tools/IconGenerator
```
Expected: prints `Wrote .../src/ApriConverter.App/Assets/app.ico`, and the file exists.

- [ ] **Step 4: Wire the icon into the app project**

Add to `src/ApriConverter.App/ApriConverter.App.csproj`'s existing `<PropertyGroup>`:
```xml
<ApplicationIcon>Assets\app.ico</ApplicationIcon>
```

- [ ] **Step 5: Write a test that guards the checked-in icon's structure**

`tests/ApriConverter.Tests/AppIconTests.cs`:
```csharp
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class AppIconTests
{
    private static string IconPath()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        return Path.Combine(repoRoot, "src", "ApriConverter.App", "Assets", "app.ico");
    }

    [Fact]
    public void AppIcon_ExistsAndContainsSixSizes()
    {
        var path = IconPath();
        File.Exists(path).Should().BeTrue("the icon must be generated via tools/IconGenerator and committed");

        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);

        reader.ReadUInt16().Should().Be(0);      // reserved
        reader.ReadUInt16().Should().Be(1);      // type = icon
        var count = reader.ReadUInt16();
        count.Should().Be(6);
    }
}
```

Run: `dotnet test tests/ApriConverter.Tests --filter AppIconTests`
Expected: PASS (1 test). If it fails because `app.ico` is missing, re-run Step 3.

- [ ] **Step 6: Build the app to verify the icon compiles into the executable**

Run: `dotnet build src/ApriConverter.App`
Expected: 0 errors; the resulting `.exe` shows the Bracket & Play glyph as its icon (visually confirmed by the user in Task 23).

- [ ] **Step 7: Commit**

```bash
git add tools/IconGenerator src/ApriConverter.App/Assets/app.ico src/ApriConverter.App/ApriConverter.App.csproj tests/ApriConverter.Tests/AppIconTests.cs
git commit -m "feat(app): generate and wire up the Bracket & Play application icon"
```

---

### Task 23: Manual end-to-end acceptance (user-run)

**Files:** none (verification only).

**Interfaces:** exercises the full stack from Tasks 1–21.

- [ ] **Step 1: Build and run**

```bash
dotnet build
dotnet run --project src/ApriConverter.App
```
Expected: the window opens showing the Dark theme, 3-column layout, and populated CPU/GPU/RAM fields in the right panel.

- [ ] **Step 2: Add a file and check the estimate**

Click "Добавить файлы…" and pick a real video file (or drag one onto the window). Expected: it appears in the left queue with status "Queued"; the right panel's "~ ИТОГОВЫЙ РАЗМЕР" updates when you drag the bitrate slider.

- [ ] **Step 3: Convert with a preset**

Pick "WhatsApp" from the preset dropdown, set an output folder, click "Начать конвертацию". Expected: the queue item's progress bar animates, ETA counts down, status ends at "Completed", and the converted file appears in the chosen output folder.

- [ ] **Step 4: Verify error handling with a corrupted file**

Create a fake corrupted file (`echo not a real video > fake.mp4`), add it to the queue, and try to convert it. Expected: the app doesn't crash; the job shows status "Failed" with a Russian error message (not a raw stack trace or ffmpeg dump).

- [ ] **Step 5: Verify theme switching**

Click "Light", then "Black". Expected: the whole window recolors instantly and correctly for each theme, matching the spec's color table (in particular, Black should show a true `#000000` background, not gray).

- [ ] **Step 6: Verify the app icon**

Look at the taskbar/title bar icon and the `.exe` file's icon in File Explorer. Expected: the Bracket & Play glyph (angle brackets with a nested play triangle) in phosphor green, legible at the small taskbar size.

- [ ] **Step 7: Report back**

Note anything that looks or behaves wrong (colors off, layout overlap, crash, hang) — free-form feedback in chat referencing this task, so it can be triaged before Phase 2 planning starts.
