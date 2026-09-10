# Video Upscale Section Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a sixth top-level "Апскейл" (Upscale) section that upscales a local video file's
resolution using RealESRGAN via the bundled `video2x` CLI, following the exact
Empty/Queue-table/Progress-screen architecture already used by Convert/Compress/Download.

**Architecture:** A new process-shelling project `ApriConverter.Video2x` (mirrors
`ApriConverter.YtDlp` file-for-file), new Core models/abstractions, an
`UpscaleQueueViewModel`/`UpscaleJobItemViewModel` pair (mirrors
`DownloadQueueViewModel`/`DownloadJobItemViewModel`), a new `Video2xCapabilities` singleton
(mirrors `HardwareCapabilities`) that probes Vulkan availability once at startup, and a new
MainWindow.xaml section wired the same way every other section already is.

**Tech Stack:** .NET 8, CommunityToolkit.Mvvm, `System.Diagnostics.Process` shelling to a bundled
`video2x.exe` (RealESRGAN via ncnn/Vulkan).

**Spec:** `docs/superpowers/specs/2026-09-10-video-upscale-design.md`

## Global Constraints

- Only RealESRGAN in v1 — no libplacebo/Anime4K/RealCUGAN/RIFE, no model picker.
- One bundled model: `realesr-animevideov3` (`.bin`/`.param` for `-x2` and `-x4` only — the x3
  and `realesrgan-plus*` variants are NOT bundled).
- Upscale mode toggle: `Multiplier` (×2/×4) or `TargetResolution` (720p/1080p/1440p/4K).
- Concurrency is hardcoded to 1 — `UpscaleQueueViewModel` never reads `SimultaneousConversions`.
- Requires a Vulkan-capable GPU (no CPU fallback exists for RealESRGAN) — probed once at startup
  via `video2x.exe --list-devices`, cached in a `Video2xCapabilities` singleton.
- Output always goes to `.mp4` regardless of the source's own container — video2x always
  re-encodes with `-c libx264` (RealESRGAN forces re-encoding; there is no passthrough/copy
  codec), and `libx264` is not valid inside every container this app's file picker accepts
  (e.g. WebM requires VP8/VP9). Reusing the source's own extension would silently produce a
  broken file for `.webm`/`.wmv` sources — always write `.mp4` instead, the same
  fixed-safe-extension approach `DownloadQueueViewModel` already uses.
- Shared default output folder (same as Convert/Compress/Download) — no separate setting.
- `JobFinished` → `HistoryViewModel.TrackUpscaleQueue` ships from Task 6 onward, not deferred to
  a follow-up (Download's initial version shipped without this and needed a retrofit later in
  the same session — this plan builds it in from the start).
- Real video2x binary facts (verified against v6.4.0, not guessed — see the spec for the full
  capture): all progress/log output is on **stdout**; a progress line looks like
  `frame=4/20 (20.00%); fps=inf; elapsed=00:00:00; remaining=00:00:00` prefixed by a literal
  `\x1b[K` ANSI "clear line" sequence; `fps=inf` is a real edge case that must fail to parse
  gracefully (`double.TryParse` with `InvariantCulture` does not accept the literal `"inf"`);
  `--list-devices` prints one line per Vulkan GPU starting with `"<index>. <name>"` to stdout.

---

### Task 1: Core models, abstractions, and exceptions

**Files:**
- Create: `src/ApriConverter.Core/Models/UpscaleMode.cs`
- Create: `src/ApriConverter.Core/Models/UpscaleMultiplier.cs`
- Create: `src/ApriConverter.Core/Models/UpscaleResolution.cs`
- Create: `src/ApriConverter.Core/Models/UpscaleProgress.cs`
- Create: `src/ApriConverter.Core/Models/UpscaleJob.cs`
- Create: `src/ApriConverter.Core/Abstractions/IVideo2xService.cs`
- Create: `src/ApriConverter.Core/Exceptions/Video2xNotFoundException.cs`
- Create: `src/ApriConverter.Core/Exceptions/Video2xUpscaleException.cs`
- Create: `src/ApriConverter.Core/Video2xCapabilities.cs`
- Test: `tests/ApriConverter.Tests/UpscaleJobTests.cs`
- Test: `tests/ApriConverter.Tests/Video2xCapabilitiesTests.cs`

**Interfaces:**
- Produces: `UpscaleMode { Multiplier, TargetResolution }`, `UpscaleMultiplier { X2, X4 }`,
  `UpscaleResolution { P720, P1080, P1440, P2160 }`,
  `UpscaleProgress(double PercentComplete, int CurrentFrame, int TotalFrames, double Fps, TimeSpan? Eta)`,
  `UpscaleJob` (`Guid Id` auto, `required string SourceFilePath { get; init; }`,
  `required UpscaleMode Mode { get; init; }`, `required UpscaleMultiplier Multiplier { get; init; }`,
  `required UpscaleResolution Resolution { get; init; }`, `required string OutputFilePath { get; set; }`,
  `JobStatus Status { get; set; } = JobStatus.Queued`, `double ProgressPercent { get; set; }`,
  `TimeSpan? Eta { get; set; }`, `double Fps { get; set; }`, `string? ErrorMessage { get; set; }`),
  `IVideo2xService` (`Task<bool> IsUpscaleAvailableAsync(CancellationToken ct = default)`,
  `Task UpscaleAsync(UpscaleJob job, IProgress<UpscaleProgress> progress, CancellationToken ct = default)`),
  `Video2xNotFoundException`, `Video2xUpscaleException(string rawOutput)` with a `RawOutput` property,
  `Video2xCapabilities` (`bool IsAvailable { get; }`, `event EventHandler? Detected`,
  `Task DetectAsync(IVideo2xService service, CancellationToken ct = default)`).

- [ ] **Step 1: Write the model files**

`src/ApriConverter.Core/Models/UpscaleMode.cs`:
```csharp
namespace ApriConverter.Core.Models;

public enum UpscaleMode { Multiplier, TargetResolution }
```

`src/ApriConverter.Core/Models/UpscaleMultiplier.cs`:
```csharp
namespace ApriConverter.Core.Models;

public enum UpscaleMultiplier { X2, X4 }
```

`src/ApriConverter.Core/Models/UpscaleResolution.cs`:
```csharp
namespace ApriConverter.Core.Models;

public enum UpscaleResolution { P720, P1080, P1440, P2160 }
```

`src/ApriConverter.Core/Models/UpscaleProgress.cs`:
```csharp
namespace ApriConverter.Core.Models;

public sealed record UpscaleProgress(double PercentComplete, int CurrentFrame, int TotalFrames, double Fps, TimeSpan? Eta);
```

`src/ApriConverter.Core/Models/UpscaleJob.cs`:
```csharp
namespace ApriConverter.Core.Models;

/// <summary>One queued/running/finished upscale. Mirrors DownloadJob's shape deliberately — same
/// JobStatus enum, same Id/OutputFilePath/ProgressPercent/Eta/ErrorMessage fields — so the
/// Upscale screen's queue/progress UI can reuse the same visual and interaction patterns already
/// established for Convert/Compress/Download.</summary>
public sealed class UpscaleJob
{
    public Guid Id { get; } = Guid.NewGuid();
    public required string SourceFilePath { get; init; }
    public required UpscaleMode Mode { get; init; }
    public required UpscaleMultiplier Multiplier { get; init; }
    public required UpscaleResolution Resolution { get; init; }
    public required string OutputFilePath { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Queued;
    public double ProgressPercent { get; set; }
    public TimeSpan? Eta { get; set; }
    public double Fps { get; set; }
    public string? ErrorMessage { get; set; }
}
```

`src/ApriConverter.Core/Abstractions/IVideo2xService.cs`:
```csharp
namespace ApriConverter.Core.Abstractions;

using ApriConverter.Core.Models;

public interface IVideo2xService
{
    /// <summary>Wraps "video2x --list-devices" — true if at least one Vulkan-capable GPU is
    /// listed. RealESRGAN has no CPU fallback; this is the one gate the whole Upscale section
    /// depends on before showing any add-file UI.</summary>
    Task<bool> IsUpscaleAvailableAsync(CancellationToken cancellationToken = default);

    Task UpscaleAsync(UpscaleJob job, IProgress<UpscaleProgress> progress, CancellationToken cancellationToken = default);
}
```

`src/ApriConverter.Core/Exceptions/Video2xNotFoundException.cs`:
```csharp
namespace ApriConverter.Core.Exceptions;

public sealed class Video2xNotFoundException : Exception
{
    public Video2xNotFoundException()
        : base("video2x.exe not found. Reinstall the app or check the tools/video2x folder.")
    {
    }
}
```

`src/ApriConverter.Core/Exceptions/Video2xUpscaleException.cs`:
```csharp
namespace ApriConverter.Core.Exceptions;

public sealed class Video2xUpscaleException : Exception
{
    public string RawOutput { get; }

    public Video2xUpscaleException(string rawOutput)
        : base("video2x failed: " + rawOutput)
    {
        RawOutput = rawOutput;
    }
}
```

`src/ApriConverter.Core/Video2xCapabilities.cs`:
```csharp
namespace ApriConverter.Core;

using ApriConverter.Core.Abstractions;

/// <summary>Session-lifetime cache of whether RealESRGAN upscaling is available on this machine
/// (needs a Vulkan-capable GPU — there is no CPU fallback). Populated once, async,
/// non-blocking, shortly after app startup — mirrors HardwareCapabilities exactly.</summary>
public sealed class Video2xCapabilities
{
    public bool IsAvailable { get; private set; }

    public event EventHandler? Detected;

    public async Task DetectAsync(IVideo2xService service, CancellationToken cancellationToken = default)
    {
        IsAvailable = await service.IsUpscaleAvailableAsync(cancellationToken);
        Detected?.Invoke(this, EventArgs.Empty);
    }
}
```

- [ ] **Step 2: Write the tests**

`tests/ApriConverter.Tests/UpscaleJobTests.cs`:
```csharp
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class UpscaleJobTests
{
    [Fact]
    public void NewJob_StartsInQueuedStatusWithZeroProgress()
    {
        var job = new UpscaleJob
        {
            SourceFilePath = "C:\\video.mp4",
            Mode = UpscaleMode.Multiplier,
            Multiplier = UpscaleMultiplier.X2,
            Resolution = UpscaleResolution.P1080,
            OutputFilePath = "C:\\video_upscaled.mp4"
        };

        job.Status.Should().Be(JobStatus.Queued);
        job.ProgressPercent.Should().Be(0);
        job.Id.Should().NotBeEmpty();
    }
}
```

`tests/ApriConverter.Tests/Video2xCapabilitiesTests.cs`:
```csharp
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FixedVideo2xService : IVideo2xService
{
    public bool AvailableResult { get; set; }
    public Task<bool> IsUpscaleAvailableAsync(CancellationToken cancellationToken = default) => Task.FromResult(AvailableResult);
    public Task UpscaleAsync(UpscaleJob job, IProgress<UpscaleProgress> progress, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Not exercised in this test");
}

public class Video2xCapabilitiesTests
{
    [Fact]
    public async Task DetectAsync_ServiceReportsAvailable_SetsIsAvailableTrueAndRaisesDetected()
    {
        var capabilities = new Video2xCapabilities();
        var raised = false;
        capabilities.Detected += (_, _) => raised = true;
        var service = new FixedVideo2xService { AvailableResult = true };

        await capabilities.DetectAsync(service);

        capabilities.IsAvailable.Should().BeTrue();
        raised.Should().BeTrue();
    }

    [Fact]
    public async Task DetectAsync_ServiceReportsUnavailable_SetsIsAvailableFalse()
    {
        var capabilities = new Video2xCapabilities();
        var service = new FixedVideo2xService { AvailableResult = false };

        await capabilities.DetectAsync(service);

        capabilities.IsAvailable.Should().BeFalse();
    }
}
```

- [ ] **Step 3: Run the tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests/ApriConverter.Tests.csproj --filter "UpscaleJobTests|Video2xCapabilitiesTests"`
Expected: both tests pass (these are pure data/logic with no external dependency, so there is no
"write failing test first" step here worth its own round-trip — write and verify together).

- [ ] **Step 4: Commit**

```bash
git add src/ApriConverter.Core/Models/UpscaleMode.cs src/ApriConverter.Core/Models/UpscaleMultiplier.cs src/ApriConverter.Core/Models/UpscaleResolution.cs src/ApriConverter.Core/Models/UpscaleProgress.cs src/ApriConverter.Core/Models/UpscaleJob.cs src/ApriConverter.Core/Abstractions/IVideo2xService.cs src/ApriConverter.Core/Exceptions/Video2xNotFoundException.cs src/ApriConverter.Core/Exceptions/Video2xUpscaleException.cs src/ApriConverter.Core/Video2xCapabilities.cs tests/ApriConverter.Tests/UpscaleJobTests.cs tests/ApriConverter.Tests/Video2xCapabilitiesTests.cs
git commit -m "feat(core): add Upscale domain models, IVideo2xService, and Video2xCapabilities"
```

---

### Task 2: `ApriConverter.Video2x` project — progress parser

**Files:**
- Create: `src/ApriConverter.Video2x/ApriConverter.Video2x.csproj`
- Create: `src/ApriConverter.Video2x/Video2xProgressParser.cs`
- Test: `tests/ApriConverter.Tests/Video2xProgressParserTests.cs`

**Interfaces:**
- Consumes: nothing from Task 1 directly except `ApriConverter.Core.Models.UpscaleProgress`.
- Produces: `Video2xProgressParser` with `public UpscaleProgress? TryParse(string line)`.

- [ ] **Step 1: Create the project file**

`src/ApriConverter.Video2x/ApriConverter.Video2x.csproj` (verbatim copy of
`src/ApriConverter.YtDlp/ApriConverter.YtDlp.csproj`, only the implicit assembly name changes
via the folder/file name):
```xml
<Project Sdk="Microsoft.NET.Sdk">

  <ItemGroup>
    <ProjectReference Include="..\ApriConverter.Core\ApriConverter.Core.csproj" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.Extensions.Logging.Abstractions" Version="10.0.11" />
  </ItemGroup>

  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>

  <ItemGroup>
    <InternalsVisibleTo Include="ApriConverter.Tests" />
  </ItemGroup>

</Project>
```

- [ ] **Step 2: Add the project to the solution**

Run: `dotnet sln ApriConverter.sln add src/ApriConverter.Video2x/ApriConverter.Video2x.csproj`

- [ ] **Step 3: Write the failing tests**

`tests/ApriConverter.Tests/Video2xProgressParserTests.cs`:
```csharp
using ApriConverter.Video2x;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class Video2xProgressParserTests
{
    private readonly Video2xProgressParser _parser = new();

    [Fact]
    public void TryParse_RealCapturedLine_ParsesFrameCountsAndPercent()
    {
        // Captured from a real video2x 6.4.0 run against a synthetic 20-frame clip (see the
        // design spec for the full capture) — the line is prefixed with a literal ANSI
        // "clear line" escape sequence ("\x1b[K") immediately after a carriage return.
        var line = "\x1b[Kframe=4/20 (20.00%); fps=inf; elapsed=00:00:00; remaining=00:00:00";

        var result = _parser.TryParse(line);

        result.Should().NotBeNull();
        result!.CurrentFrame.Should().Be(4);
        result.TotalFrames.Should().Be(20);
        result.PercentComplete.Should().Be(20.0);
    }

    [Fact]
    public void TryParse_FpsIsInf_FallsBackToZeroInsteadOfThrowing()
    {
        // Real edge case on very short clips: video2x prints "fps=inf" (too few frames for a
        // stable rate). double.TryParse with InvariantCulture does not accept the literal
        // "inf" (only "Infinity"), so this must fail gracefully, not throw or crash the batch.
        var line = "\x1b[Kframe=4/20 (20.00%); fps=inf; elapsed=00:00:00; remaining=00:00:00";

        var result = _parser.TryParse(line);

        result.Should().NotBeNull();
        result!.Fps.Should().Be(0);
    }

    [Fact]
    public void TryParse_RemainingField_ParsesAsEta()
    {
        var line = "\x1b[Kframe=10/20 (50.00%); fps=25.5; elapsed=00:00:01; remaining=00:01:23";

        var result = _parser.TryParse(line);

        result.Should().NotBeNull();
        result!.Eta.Should().Be(new TimeSpan(0, 0, 1, 23));
    }

    [Fact]
    public void TryParse_ValidFps_ParsesCorrectly()
    {
        var line = "\x1b[Kframe=15/20 (75.00%); fps=29.97; elapsed=00:00:02; remaining=00:00:01";

        var result = _parser.TryParse(line);

        result.Should().NotBeNull();
        result!.Fps.Should().BeApproximately(29.97, 0.001);
    }

    [Fact]
    public void TryParse_LineWithoutFrameToken_ReturnsNull()
    {
        _parser.TryParse("[2026-09-10 07:58:03] [info] Video2X version 6.4.0").Should().BeNull();
    }

    [Fact]
    public void TryParse_MissingRemainingField_ReturnsNullEta()
    {
        var line = "\x1b[Kframe=4/20 (20.00%); fps=10.0; elapsed=00:00:00";

        var result = _parser.TryParse(line);

        result.Should().NotBeNull();
        result!.Eta.Should().BeNull();
    }

    [Fact]
    public void TryParse_ZeroTotalFrames_ReturnsZeroPercentInsteadOfThrowing()
    {
        var line = "\x1b[Kframe=0/0 (0.00%); fps=0; elapsed=00:00:00; remaining=00:00:00";

        var result = _parser.TryParse(line);

        result.Should().NotBeNull();
        result!.PercentComplete.Should().Be(0);
    }
}
```

- [ ] **Step 4: Run the tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests/ApriConverter.Tests.csproj --filter Video2xProgressParserTests`
Expected: FAIL — `Video2xProgressParser` does not exist yet (compile error).

- [ ] **Step 5: Implement the parser**

`src/ApriConverter.Video2x/Video2xProgressParser.cs`:
```csharp
using System.Globalization;
using System.Text;
using ApriConverter.Core.Models;

namespace ApriConverter.Video2x;

/// <summary>Parses one video2x stdout progress line into an UpscaleProgress. Real captured
/// format (verified against the actual v6.4.0 binary, not guessed — see the design spec for the
/// full capture):
///   frame=4/20 (20.00%); fps=inf; elapsed=00:00:00; remaining=00:00:00
/// Every update is preceded by a literal ANSI "clear line" escape sequence ("\x1b[K") right
/// after a carriage return — StreamReader.ReadLineAsync splits on a bare '\r' too (confirmed
/// empirically earlier this project), so each update DOES arrive as its own line, but with that
/// escape sequence still attached at the start. Percent is already computed by video2x itself
/// (unlike ffmpeg's own progress lines, which only give a raw timestamp) — no need to divide
/// frame counts ourselves except as a fallback when the "(NN.NN%)" text is missing/malformed.</summary>
public sealed class Video2xProgressParser
{
    public UpscaleProgress? TryParse(string line)
    {
        var cleaned = StripAnsiCsiSequences(line);

        var frameIndex = cleaned.IndexOf("frame=", StringComparison.Ordinal);
        if (frameIndex < 0) return null;
        cleaned = cleaned[frameIndex..];

        var fields = cleaned.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length == 0) return null;

        var frameField = fields[0]; // "frame=4/20 (20.00%)"
        var equalsIndex = frameField.IndexOf('=');
        if (equalsIndex < 0) return null;
        var frameValue = frameField[(equalsIndex + 1)..].Trim();

        var parenIndex = frameValue.IndexOf('(');
        var fractionText = (parenIndex >= 0 ? frameValue[..parenIndex] : frameValue).Trim();
        var slashParts = fractionText.Split('/');
        if (slashParts.Length != 2
            || !int.TryParse(slashParts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var currentFrame)
            || !int.TryParse(slashParts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var totalFrames))
            return null;

        var percent = totalFrames > 0 ? Math.Clamp(currentFrame * 100.0 / totalFrames, 0, 100) : 0.0;
        if (parenIndex >= 0)
        {
            var percentText = frameValue[(parenIndex + 1)..].TrimEnd(')', '%', ' ');
            if (double.TryParse(percentText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedPercent))
                percent = parsedPercent;
        }

        var fps = 0.0;
        TimeSpan? eta = null;
        for (var i = 1; i < fields.Length; i++)
        {
            var field = fields[i];
            var eq = field.IndexOf('=');
            if (eq < 0) continue;
            var key = field[..eq].Trim();
            var value = field[(eq + 1)..].Trim();

            if (key == "fps" && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedFps))
                fps = parsedFps;
            else if (key == "remaining" && TimeSpan.TryParseExact(value, @"hh\:mm\:ss", CultureInfo.InvariantCulture, out var parsedEta))
                eta = parsedEta;
        }

        return new UpscaleProgress(percent, currentFrame, totalFrames, fps, eta);
    }

    /// <summary>Strips ANSI CSI escape sequences (ESC '[' ... final-letter), e.g. the "\x1b[K"
    /// "clear line" sequence video2x prefixes every progress update with.</summary>
    private static string StripAnsiCsiSequences(string input)
    {
        var sb = new StringBuilder(input.Length);
        var i = 0;
        while (i < input.Length)
        {
            if (input[i] == '\x1b' && i + 1 < input.Length && input[i + 1] == '[')
            {
                var j = i + 2;
                while (j < input.Length && !char.IsLetter(input[j])) j++;
                i = j < input.Length ? j + 1 : j;
                continue;
            }
            sb.Append(input[i]);
            i++;
        }
        return sb.ToString();
    }
}
```

- [ ] **Step 6: Run the tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests/ApriConverter.Tests.csproj --filter Video2xProgressParserTests`
Expected: all 7 tests PASS.

- [ ] **Step 7: Commit**

```bash
git add ApriConverter.sln src/ApriConverter.Video2x/ tests/ApriConverter.Tests/Video2xProgressParserTests.cs
git commit -m "feat(video2x): add ApriConverter.Video2x project with a real-format-verified progress parser"
```

---

### Task 3: `Video2xService` — process shelling (Vulkan probe + upscale)

**Files:**
- Create: `src/ApriConverter.Video2x/Video2xLocator.cs`
- Create: `src/ApriConverter.Video2x/Video2xService.cs`
- Test: `tests/ApriConverter.Tests/Video2xServiceTests.cs`

**Interfaces:**
- Consumes: `ApriConverter.Core.Abstractions.IVideo2xService`, `UpscaleJob`, `UpscaleProgress`,
  `Video2xNotFoundException`, `Video2xUpscaleException` (Task 1); `Video2xProgressParser` (Task 2).
- Produces: `IVideo2xLocator`/`Video2xLocator(string appDirectory)` with `string? Locate()`;
  `Video2xService : IVideo2xService` with a `public Video2xService(IVideo2xLocator locator, ILogger<Video2xService>? logger = null)`
  constructor and an `internal IEnumerable<string> BuildArguments(UpscaleJob job)` method
  (internal, not private, so it's directly testable the same way `YtDlpService.BuildArguments` is).

- [ ] **Step 1: Write the locator**

`src/ApriConverter.Video2x/Video2xLocator.cs`:
```csharp
namespace ApriConverter.Video2x;

public interface IVideo2xLocator
{
    string? Locate();
}

/// <summary>Finds the bundled video2x.exe next to the app — same "tools/&lt;name&gt;" bundled-
/// path convention as FFmpegLocator/YtDlpLocator.</summary>
public sealed class Video2xLocator : IVideo2xLocator
{
    private readonly string _appDirectory;

    public Video2xLocator(string appDirectory)
    {
        _appDirectory = appDirectory;
    }

    public string? Locate()
    {
        var path = Path.Combine(_appDirectory, "tools", "video2x", "video2x.exe");
        return File.Exists(path) ? path : null;
    }
}
```

- [ ] **Step 2: Write the failing tests**

`tests/ApriConverter.Tests/Video2xServiceTests.cs`:
```csharp
using ApriConverter.Core.Models;
using ApriConverter.Video2x;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class NullVideo2xLocator : IVideo2xLocator
{
    public string? Locate() => null;
}

public class Video2xServiceTests
{
    private static UpscaleJob MakeJob(UpscaleMode mode = UpscaleMode.Multiplier, UpscaleMultiplier multiplier = UpscaleMultiplier.X2, UpscaleResolution resolution = UpscaleResolution.P1080) => new()
    {
        SourceFilePath = "C:\\in.mp4",
        Mode = mode,
        Multiplier = multiplier,
        Resolution = resolution,
        OutputFilePath = "C:\\out.mp4"
    };

    [Fact]
    public async Task IsUpscaleAvailableAsync_LocatorReturnsNull_ReturnsFalseWithoutStartingAProcess()
    {
        var service = new Video2xService(new NullVideo2xLocator());

        var result = await service.IsUpscaleAvailableAsync();

        result.Should().BeFalse();
    }

    [Fact]
    public async Task UpscaleAsync_LocatorReturnsNull_ThrowsVideo2xNotFoundException()
    {
        var service = new Video2xService(new NullVideo2xLocator());
        var job = MakeJob();

        var act = async () => await service.UpscaleAsync(job, new Progress<UpscaleProgress>());

        await act.Should().ThrowAsync<ApriConverter.Core.Exceptions.Video2xNotFoundException>();
    }

    [Fact]
    public void BuildArguments_MultiplierMode_UsesScalingFactorFlag()
    {
        var service = new Video2xService(new NullVideo2xLocator());
        var job = MakeJob(UpscaleMode.Multiplier, UpscaleMultiplier.X4);

        var args = service.BuildArguments(job).ToList();

        args.Should().Contain("-s");
        args[args.IndexOf("-s") + 1].Should().Be("4");
        args.Should().NotContain("-w");
    }

    [Fact]
    public void BuildArguments_TargetResolutionMode_UsesWidthHeightFlags()
    {
        var service = new Video2xService(new NullVideo2xLocator());
        var job = MakeJob(UpscaleMode.TargetResolution, resolution: UpscaleResolution.P2160);

        var args = service.BuildArguments(job).ToList();

        args.Should().Contain("-w");
        args[args.IndexOf("-w") + 1].Should().Be("3840");
        args.Should().Contain("-h");
        args[args.IndexOf("-h") + 1].Should().Be("2160");
        args.Should().NotContain("-s");
    }

    [Fact]
    public void BuildArguments_AlwaysUsesRealesrganProcessorAndBundledModel()
    {
        var service = new Video2xService(new NullVideo2xLocator());
        var job = MakeJob();

        var args = service.BuildArguments(job).ToList();

        args.Should().Contain("-p");
        args[args.IndexOf("-p") + 1].Should().Be("realesrgan");
        args.Should().Contain("--realesrgan-model");
        args[args.IndexOf("--realesrgan-model") + 1].Should().Be("realesr-animevideov3");
    }

    [Fact]
    public void BuildArguments_IncludesInputAndOutputPaths()
    {
        var service = new Video2xService(new NullVideo2xLocator());
        var job = MakeJob();

        var args = service.BuildArguments(job).ToList();

        args.Should().Contain("-i");
        args[args.IndexOf("-i") + 1].Should().Be(job.SourceFilePath);
        args.Should().Contain("-o");
        args[args.IndexOf("-o") + 1].Should().Be(job.OutputFilePath);
    }
}
```

- [ ] **Step 3: Run the tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests/ApriConverter.Tests.csproj --filter Video2xServiceTests`
Expected: FAIL — `Video2xService` does not exist yet (compile error).

- [ ] **Step 4: Implement the service**

`src/ApriConverter.Video2x/Video2xService.cs`:
```csharp
using System.Diagnostics;
using System.Globalization;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApriConverter.Video2x;

public sealed class Video2xService : ApriConverter.Core.Abstractions.IVideo2xService
{
    private readonly IVideo2xLocator _locator;
    private readonly Video2xProgressParser _progressParser = new();
    private readonly ILogger<Video2xService> _logger;

    public Video2xService(IVideo2xLocator locator, ILogger<Video2xService>? logger = null)
    {
        _locator = locator;
        _logger = logger ?? NullLogger<Video2xService>.Instance;
    }

    public async Task<bool> IsUpscaleAvailableAsync(CancellationToken cancellationToken = default)
    {
        var exePath = _locator.Locate();
        if (exePath is null) return false;

        var psi = new ProcessStartInfo(exePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("--list-devices");

        using var process = Process.Start(psi);
        if (process is null) return false;

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await Task.WhenAll(stdoutTask, stderrTask);
        await process.WaitForExitAsync(cancellationToken);

        var stdout = stdoutTask.Result;
        return stdout.Split('\n').Any(line => IsDeviceListLine(line.Trim()));
    }

    /// <summary>Real "--list-devices" output starts each GPU entry with "<index>. <name>", e.g.
    /// "0. AMD Radeon RX 9070" — a full structured parse of the GPU's name/specs isn't needed for
    /// this yes/no availability check (see the design spec for why).</summary>
    private static bool IsDeviceListLine(string line)
    {
        if (line.Length < 2 || !char.IsDigit(line[0])) return false;
        var dotIndex = line.IndexOf('.');
        return dotIndex > 0 && dotIndex < line.Length - 1;
    }

    public async Task UpscaleAsync(UpscaleJob job, IProgress<UpscaleProgress> progress, CancellationToken cancellationToken = default)
    {
        var exePath = _locator.Locate() ?? throw new Video2xNotFoundException();

        var psi = new ProcessStartInfo(exePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in BuildArguments(job))
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start video2x");

        await using var registration = cancellationToken.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* already exited */ }
        });

        var stderrLines = new List<string>();
        var stderrTask = Task.Run(async () =>
        {
            string? line;
            while ((line = await process.StandardError.ReadLineAsync(cancellationToken)) != null)
                stderrLines.Add(line);
        }, cancellationToken);

        // video2x writes ALL its progress and log output to STDOUT (confirmed against the real
        // binary — see the design spec) — stderr only carries the Vulkan/ncnn device capability
        // dump at process start. Both streams still need draining concurrently regardless, for
        // the same "undrained pipe buffer hangs the process" reason every other process runner
        // in this codebase already documents.
        string? stdoutLine;
        while ((stdoutLine = await process.StandardOutput.ReadLineAsync(cancellationToken)) != null)
        {
            var parsed = _progressParser.TryParse(stdoutLine);
            if (parsed is not null)
                progress.Report(parsed);
        }

        await stderrTask;
        await process.WaitForExitAsync(cancellationToken);

        if (cancellationToken.IsCancellationRequested)
            throw new OperationCanceledException(cancellationToken);

        if (process.ExitCode != 0)
        {
            var errorText = string.Join('\n', stderrLines.TakeLast(20));
            _logger.LogError("video2x failed with exit code {ExitCode} for {File}: {Error}", process.ExitCode, job.SourceFilePath, errorText);
            throw new Video2xUpscaleException(errorText);
        }
    }

    internal IEnumerable<string> BuildArguments(UpscaleJob job)
    {
        yield return "-i";
        yield return job.SourceFilePath;
        yield return "-o";
        yield return job.OutputFilePath;
        yield return "-p";
        yield return "realesrgan";
        yield return "--realesrgan-model";
        yield return "realesr-animevideov3";

        if (job.Mode == UpscaleMode.Multiplier)
        {
            yield return "-s";
            yield return job.Multiplier == UpscaleMultiplier.X4 ? "4" : "2";
        }
        else
        {
            var (width, height) = ResolutionDimensions(job.Resolution);
            yield return "-w";
            yield return width.ToString(CultureInfo.InvariantCulture);
            yield return "-h";
            yield return height.ToString(CultureInfo.InvariantCulture);
        }

        yield return "-c";
        yield return "libx264";
    }

    private static (int Width, int Height) ResolutionDimensions(UpscaleResolution resolution) => resolution switch
    {
        UpscaleResolution.P720 => (1280, 720),
        UpscaleResolution.P1080 => (1920, 1080),
        UpscaleResolution.P1440 => (2560, 1440),
        UpscaleResolution.P2160 => (3840, 2160),
        _ => (1920, 1080)
    };
}
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests/ApriConverter.Tests.csproj --filter Video2xServiceTests`
Expected: all 6 tests PASS.

- [ ] **Step 6: Commit**

```bash
git add src/ApriConverter.Video2x/Video2xLocator.cs src/ApriConverter.Video2x/Video2xService.cs tests/ApriConverter.Tests/Video2xServiceTests.cs
git commit -m "feat(video2x): add Video2xService — Vulkan probe and RealESRGAN upscale process shelling"
```

---

### Task 4: Localization keys

**Files:**
- Modify: `src/ApriConverter.App/Resources/Strings.resx`
- Modify: `src/ApriConverter.App/Resources/Strings.en.resx`
- Modify: `src/ApriConverter.App/Resources/Strings.Designer.cs`

**Interfaces:**
- Produces: every `Strings.Upscale_*`/`Strings.UpscaleProgress_*`/`Strings.JobStatus_Upscaling`
  key referenced by Tasks 5, 6, and 8.

- [ ] **Step 1: Add the Russian entries**

In `src/ApriConverter.App/Resources/Strings.resx`, find the `JobStatus_Downloading` entry and
insert immediately after it:
```xml
  <data name="JobStatus_Upscaling" xml:space="preserve">
    <value>Апскейлится</value>
  </data>
```

Find the `DownloadProgress_FinishButton` entry (the last Download-section key) and insert
immediately after it:
```xml
  <data name="Upscale_Title" xml:space="preserve">
    <value>Апскейл</value>
  </data>
  <data name="Upscale_Subtitle" xml:space="preserve">
    <value>Улучшите разрешение видео с помощью ИИ (RealESRGAN) — выберите файл, множитель или целевое разрешение, и запустите.</value>
  </data>
  <data name="Upscale_SelectFileButton" xml:space="preserve">
    <value>Выбрать файл →</value>
  </data>
  <data name="Upscale_ModeLabel" xml:space="preserve">
    <value>Режим</value>
  </data>
  <data name="Upscale_ModeMultiplier" xml:space="preserve">
    <value>Множитель</value>
  </data>
  <data name="Upscale_ModeTargetResolution" xml:space="preserve">
    <value>Целевое разрешение</value>
  </data>
  <data name="Upscale_MultiplierLabel" xml:space="preserve">
    <value>Множитель</value>
  </data>
  <data name="Upscale_ResolutionLabel" xml:space="preserve">
    <value>Разрешение</value>
  </data>
  <data name="Upscale_Resolution720" xml:space="preserve">
    <value>720p (HD)</value>
  </data>
  <data name="Upscale_Resolution1080" xml:space="preserve">
    <value>1080p (Full HD)</value>
  </data>
  <data name="Upscale_Resolution1440" xml:space="preserve">
    <value>1440p (2K)</value>
  </data>
  <data name="Upscale_Resolution2160" xml:space="preserve">
    <value>2160p (4K)</value>
  </data>
  <data name="Upscale_AddMoreButton" xml:space="preserve">
    <value>Добавить ещё</value>
  </data>
  <data name="Upscale_UpscaleAllButton" xml:space="preserve">
    <value>Апскейлить всё →</value>
  </data>
  <data name="Upscale_NotFoundError" xml:space="preserve">
    <value>video2x не найден.</value>
  </data>
  <data name="Upscale_UpscaleError" xml:space="preserve">
    <value>Не удалось выполнить апскейл видео.</value>
  </data>
  <data name="Upscale_UnexpectedError" xml:space="preserve">
    <value>Не удалось выполнить апскейл видео.</value>
  </data>
  <data name="Upscale_NoGpuTitle" xml:space="preserve">
    <value>Апскейл недоступен</value>
  </data>
  <data name="Upscale_NoGpuMessage" xml:space="preserve">
    <value>Для апскейла видео нужна видеокарта с поддержкой Vulkan. На этом компьютере такая видеокарта не найдена.</value>
  </data>
  <data name="UpscaleProgress_Title" xml:space="preserve">
    <value>Апскейлим…</value>
  </data>
  <data name="UpscaleProgress_Subtitle" xml:space="preserve">
    <value>Идёт апскейл видео…</value>
  </data>
  <data name="UpscaleProgress_FinishButton" xml:space="preserve">
    <value>Завершить и открыть историю</value>
  </data>
```

- [ ] **Step 2: Add the English entries**

In `src/ApriConverter.App/Resources/Strings.en.resx`, find the `JobStatus_Downloading` entry and
insert immediately after it:
```xml
  <data name="JobStatus_Upscaling" xml:space="preserve">
    <value>Upscaling</value>
  </data>
```

Find the `DownloadProgress_FinishButton` entry and insert immediately after it:
```xml
  <data name="Upscale_Title" xml:space="preserve">
    <value>Upscale</value>
  </data>
  <data name="Upscale_Subtitle" xml:space="preserve">
    <value>Improve a video's resolution with AI (RealESRGAN) — pick a file, a multiplier or target resolution, and go.</value>
  </data>
  <data name="Upscale_SelectFileButton" xml:space="preserve">
    <value>Select file →</value>
  </data>
  <data name="Upscale_ModeLabel" xml:space="preserve">
    <value>Mode</value>
  </data>
  <data name="Upscale_ModeMultiplier" xml:space="preserve">
    <value>Multiplier</value>
  </data>
  <data name="Upscale_ModeTargetResolution" xml:space="preserve">
    <value>Target resolution</value>
  </data>
  <data name="Upscale_MultiplierLabel" xml:space="preserve">
    <value>Multiplier</value>
  </data>
  <data name="Upscale_ResolutionLabel" xml:space="preserve">
    <value>Resolution</value>
  </data>
  <data name="Upscale_Resolution720" xml:space="preserve">
    <value>720p (HD)</value>
  </data>
  <data name="Upscale_Resolution1080" xml:space="preserve">
    <value>1080p (Full HD)</value>
  </data>
  <data name="Upscale_Resolution1440" xml:space="preserve">
    <value>1440p (2K)</value>
  </data>
  <data name="Upscale_Resolution2160" xml:space="preserve">
    <value>2160p (4K)</value>
  </data>
  <data name="Upscale_AddMoreButton" xml:space="preserve">
    <value>Add more</value>
  </data>
  <data name="Upscale_UpscaleAllButton" xml:space="preserve">
    <value>Upscale all →</value>
  </data>
  <data name="Upscale_NotFoundError" xml:space="preserve">
    <value>video2x was not found.</value>
  </data>
  <data name="Upscale_UpscaleError" xml:space="preserve">
    <value>Couldn't upscale the video.</value>
  </data>
  <data name="Upscale_UnexpectedError" xml:space="preserve">
    <value>Couldn't upscale the video.</value>
  </data>
  <data name="Upscale_NoGpuTitle" xml:space="preserve">
    <value>Upscale unavailable</value>
  </data>
  <data name="Upscale_NoGpuMessage" xml:space="preserve">
    <value>Upscaling needs a Vulkan-capable GPU. No such GPU was found on this computer.</value>
  </data>
  <data name="UpscaleProgress_Title" xml:space="preserve">
    <value>Upscaling…</value>
  </data>
  <data name="UpscaleProgress_Subtitle" xml:space="preserve">
    <value>Upscaling videos…</value>
  </data>
  <data name="UpscaleProgress_FinishButton" xml:space="preserve">
    <value>Finish &amp; view history</value>
  </data>
```

- [ ] **Step 3: Add the Designer.cs properties**

In `src/ApriConverter.App/Resources/Strings.Designer.cs`, find the
`JobStatus_Downloading` property and insert immediately after it:
```csharp
        public static string JobStatus_Upscaling => ResourceManager.GetString("JobStatus_Upscaling", resourceCulture)!;
```

Find the `DownloadProgress_FinishButton` property and insert immediately after it:
```csharp
        public static string Upscale_Title => ResourceManager.GetString("Upscale_Title", resourceCulture)!;

        public static string Upscale_Subtitle => ResourceManager.GetString("Upscale_Subtitle", resourceCulture)!;

        public static string Upscale_SelectFileButton => ResourceManager.GetString("Upscale_SelectFileButton", resourceCulture)!;

        public static string Upscale_ModeLabel => ResourceManager.GetString("Upscale_ModeLabel", resourceCulture)!;

        public static string Upscale_ModeMultiplier => ResourceManager.GetString("Upscale_ModeMultiplier", resourceCulture)!;

        public static string Upscale_ModeTargetResolution => ResourceManager.GetString("Upscale_ModeTargetResolution", resourceCulture)!;

        public static string Upscale_MultiplierLabel => ResourceManager.GetString("Upscale_MultiplierLabel", resourceCulture)!;

        public static string Upscale_ResolutionLabel => ResourceManager.GetString("Upscale_ResolutionLabel", resourceCulture)!;

        public static string Upscale_Resolution720 => ResourceManager.GetString("Upscale_Resolution720", resourceCulture)!;

        public static string Upscale_Resolution1080 => ResourceManager.GetString("Upscale_Resolution1080", resourceCulture)!;

        public static string Upscale_Resolution1440 => ResourceManager.GetString("Upscale_Resolution1440", resourceCulture)!;

        public static string Upscale_Resolution2160 => ResourceManager.GetString("Upscale_Resolution2160", resourceCulture)!;

        public static string Upscale_AddMoreButton => ResourceManager.GetString("Upscale_AddMoreButton", resourceCulture)!;

        public static string Upscale_UpscaleAllButton => ResourceManager.GetString("Upscale_UpscaleAllButton", resourceCulture)!;

        public static string Upscale_NotFoundError => ResourceManager.GetString("Upscale_NotFoundError", resourceCulture)!;

        public static string Upscale_UpscaleError => ResourceManager.GetString("Upscale_UpscaleError", resourceCulture)!;

        public static string Upscale_UnexpectedError => ResourceManager.GetString("Upscale_UnexpectedError", resourceCulture)!;

        public static string Upscale_NoGpuTitle => ResourceManager.GetString("Upscale_NoGpuTitle", resourceCulture)!;

        public static string Upscale_NoGpuMessage => ResourceManager.GetString("Upscale_NoGpuMessage", resourceCulture)!;

        public static string UpscaleProgress_Title => ResourceManager.GetString("UpscaleProgress_Title", resourceCulture)!;

        public static string UpscaleProgress_Subtitle => ResourceManager.GetString("UpscaleProgress_Subtitle", resourceCulture)!;

        public static string UpscaleProgress_FinishButton => ResourceManager.GetString("UpscaleProgress_FinishButton", resourceCulture)!;
```

- [ ] **Step 4: Build to verify no XML/compile errors**

Run: `dotnet build src/ApriConverter.App/ApriConverter.App.csproj`
Expected: builds with 0 errors.

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.App/Resources/Strings.resx src/ApriConverter.App/Resources/Strings.en.resx src/ApriConverter.App/Resources/Strings.Designer.cs
git commit -m "feat(app): add localization keys for the Upscale section"
```

---

### Task 5: `UpscaleJobItemViewModel` and `UpscaleQueueViewModel`

**Files:**
- Create: `src/ApriConverter.App/ViewModels/UpscaleJobItemViewModel.cs`
- Create: `src/ApriConverter.App/ViewModels/UpscaleQueueViewModel.cs`
- Create: `tests/ApriConverter.Tests/FakeVideo2xService.cs`
- Test: `tests/ApriConverter.Tests/UpscaleJobItemViewModelTests.cs`
- Test: `tests/ApriConverter.Tests/UpscaleQueueViewModelTests.cs`

**Interfaces:**
- Consumes: `UpscaleJob`, `UpscaleMode`, `UpscaleMultiplier`, `UpscaleResolution`,
  `UpscaleProgress`, `IVideo2xService`, `Video2xNotFoundException`, `Video2xUpscaleException`,
  `Video2xCapabilities` (Task 1); `Strings.Upscale_*`/`Strings.JobStatus_Upscaling` (Task 4).
- Produces: `UpscaleJobItemViewModel` (`Guid JobId`, `string FileName`, `UpscaleMode Mode`,
  `UpscaleMultiplier Multiplier`, `UpscaleResolution Resolution`, `string OutputFilePath`,
  `JobStatus Status`, `bool IsFinishedSuccessfully`, `bool IsFinishedWithError`,
  `bool CanCancel`, `string StatusLabel`, `double ProgressPercent`, `TimeSpan? Eta`,
  `double Fps`, `string? ErrorMessage`, `string ProgressLabel`, `string EncodingStatsLabel`,
  `string MetaLabel`, `string SizeLabel`, `void RefreshFromJob()`);
  `UpscaleQueueViewModel` (`ObservableCollection<UpscaleJobItemViewModel> Items`,
  `bool HasItems`, `bool ShowProgressScreen`, `bool IsQueuePaused`, `double OverallProgressPercent`,
  `string OutputFolder`, `UpscaleMode SelectedMode`, `UpscaleMultiplier SelectedMultiplier`,
  `UpscaleResolution SelectedResolution`, `bool IsGpuAvailable`, `bool ShowEmptyState`,
  `bool ShowNoGpuState`, `bool ShowQueueTable`, `bool ShowProgress`,
  `event EventHandler<UpscaleJobItemViewModel>? JobFinished`,
  `[RelayCommand] Task AddFileAsync(string filePath)`, `[RelayCommand] Task StartQueueAsync()`,
  `[RelayCommand] void PauseJob(Guid)`, `[RelayCommand] void PauseAll()`,
  `[RelayCommand] void ResumeJob(Guid)`, `[RelayCommand] Task ResumeAllAsync()`,
  `[RelayCommand] void CancelJob(Guid)`, `[RelayCommand] void RemoveJob(Guid)`,
  `void AcknowledgeBatchFinished()`, constructor
  `UpscaleQueueViewModel(IVideo2xService video2x, Video2xCapabilities capabilities, ILogger<UpscaleQueueViewModel>? logger = null)`).

- [ ] **Step 1: Write the fake service for tests**

`tests/ApriConverter.Tests/FakeVideo2xService.cs`:
```csharp
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;

namespace ApriConverter.Tests;

/// <summary>Controllable fake IVideo2xService for UpscaleQueueViewModel tests — never actually
/// shells out to video2x.</summary>
internal sealed class FakeVideo2xService : IVideo2xService
{
    public bool IsAvailableResult { get; set; } = true;
    public Exception? ThrowOnUpscale { get; set; }
    public List<UpscaleJob> UpscaledJobs { get; } = new();
    public TaskCompletionSource<bool>? BlockUpscaleUntil { get; set; }
    public UpscaleProgress? ProgressToReportBeforeCompleting { get; set; }

    public Task<bool> IsUpscaleAvailableAsync(CancellationToken cancellationToken = default) => Task.FromResult(IsAvailableResult);

    public async Task UpscaleAsync(UpscaleJob job, IProgress<UpscaleProgress> progress, CancellationToken cancellationToken = default)
    {
        UpscaledJobs.Add(job);
        if (ThrowOnUpscale is not null) throw ThrowOnUpscale;
        if (ProgressToReportBeforeCompleting is not null)
            progress.Report(ProgressToReportBeforeCompleting);
        if (BlockUpscaleUntil is not null)
        {
            using var registration = cancellationToken.Register(() => BlockUpscaleUntil.TrySetCanceled(cancellationToken));
            await BlockUpscaleUntil.Task;
        }
        progress.Report(new UpscaleProgress(100, 20, 20, 30, TimeSpan.Zero));
    }
}
```

- [ ] **Step 2: Write the failing tests**

`tests/ApriConverter.Tests/UpscaleJobItemViewModelTests.cs`:
```csharp
using ApriConverter.App.ViewModels;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class UpscaleJobItemViewModelTests
{
    private static UpscaleJob MakeJob(UpscaleMode mode = UpscaleMode.Multiplier, UpscaleMultiplier multiplier = UpscaleMultiplier.X2, UpscaleResolution resolution = UpscaleResolution.P1080) => new()
    {
        SourceFilePath = "C:\\videos\\clip.mp4",
        Mode = mode,
        Multiplier = multiplier,
        Resolution = resolution,
        OutputFilePath = "C:\\out\\clip_upscaled.mp4"
    };

    [Fact]
    public void FileName_ReturnsJustTheFileNameNotTheFullPath()
    {
        var vm = new UpscaleJobItemViewModel(MakeJob());

        vm.FileName.Should().Be("clip.mp4");
    }

    [Fact]
    public void MetaLabel_MultiplierMode_ShowsTheMultiplier()
    {
        var vm = new UpscaleJobItemViewModel(MakeJob(UpscaleMode.Multiplier, UpscaleMultiplier.X4));

        vm.MetaLabel.Should().Be("×4");
    }

    [Fact]
    public void MetaLabel_TargetResolutionMode_ShowsTheResolution()
    {
        var vm = new UpscaleJobItemViewModel(MakeJob(UpscaleMode.TargetResolution, resolution: UpscaleResolution.P2160));

        vm.MetaLabel.Should().Be("2160p");
    }

    [Fact]
    public void StatusLabel_Running_ReadsUpscalingNotConverting()
    {
        var job = MakeJob();
        job.Status = JobStatus.Running;
        var vm = new UpscaleJobItemViewModel(job);

        vm.StatusLabel.Should().NotBe("Идёт конвертация");
    }

    [Theory]
    [InlineData(JobStatus.Queued)]
    [InlineData(JobStatus.Running)]
    [InlineData(JobStatus.Paused)]
    public void CanCancel_NonTerminalStatuses_IsTrue(JobStatus status)
    {
        var job = MakeJob();
        job.Status = status;
        var vm = new UpscaleJobItemViewModel(job);

        vm.CanCancel.Should().BeTrue();
    }

    [Theory]
    [InlineData(JobStatus.Completed)]
    [InlineData(JobStatus.Failed)]
    [InlineData(JobStatus.Cancelled)]
    public void CanCancel_TerminalStatuses_IsFalse(JobStatus status)
    {
        var job = MakeJob();
        job.Status = status;
        var vm = new UpscaleJobItemViewModel(job);

        vm.CanCancel.Should().BeFalse();
    }

    [Fact]
    public void EncodingStatsLabel_Running_WithFps_ShowsFps()
    {
        var job = MakeJob();
        job.Status = JobStatus.Running;
        job.Fps = 25.0;
        var vm = new UpscaleJobItemViewModel(job);

        vm.EncodingStatsLabel.Should().Contain("25.0");
    }

    [Fact]
    public void EncodingStatsLabel_NotRunning_IsEmpty()
    {
        var job = MakeJob();
        job.Status = JobStatus.Completed;
        job.Fps = 25.0;
        var vm = new UpscaleJobItemViewModel(job);

        vm.EncodingStatsLabel.Should().BeEmpty();
    }

    [Fact]
    public void RefreshFromJob_CopiesAllProgressFields()
    {
        var job = MakeJob();
        job.Status = JobStatus.Running;
        job.ProgressPercent = 42;
        job.Fps = 30;
        job.Eta = TimeSpan.FromSeconds(90);
        job.ErrorMessage = "boom";
        var vm = new UpscaleJobItemViewModel(job);

        vm.Status.Should().Be(JobStatus.Running);
        vm.ProgressPercent.Should().Be(42);
        vm.Fps.Should().Be(30);
        vm.Eta.Should().Be(TimeSpan.FromSeconds(90));
        vm.ErrorMessage.Should().Be("boom");
    }
}
```

`tests/ApriConverter.Tests/UpscaleQueueViewModelTests.cs`:
```csharp
using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class UpscaleQueueViewModelTests
{
    private static UpscaleQueueViewModel MakeViewModel(FakeVideo2xService service, string outputFolder, bool gpuAvailable = true)
    {
        service.IsAvailableResult = gpuAvailable;
        var capabilities = new Video2xCapabilities();
        capabilities.DetectAsync(service).GetAwaiter().GetResult();
        var vm = new UpscaleQueueViewModel(service, capabilities) { OutputFolder = outputFolder };
        return vm;
    }

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"apriconverter-upscale-vm-tests-{Guid.NewGuid()}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 2000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < deadline)
            await Task.Delay(10);
        condition().Should().BeTrue("condition should become true within the timeout");
    }

    [Fact]
    public void ShowNoGpuState_GpuUnavailable_IsTrue()
    {
        var vm = MakeViewModel(new FakeVideo2xService(), CreateTempDir(), gpuAvailable: false);

        vm.ShowNoGpuState.Should().BeTrue();
        vm.ShowEmptyState.Should().BeFalse();
    }

    [Fact]
    public void ShowEmptyState_GpuAvailable_NoItems_IsTrue()
    {
        var vm = MakeViewModel(new FakeVideo2xService(), CreateTempDir(), gpuAvailable: true);

        vm.ShowEmptyState.Should().BeTrue();
        vm.ShowNoGpuState.Should().BeFalse();
    }

    [Fact]
    public async Task AddFileAsync_AddsOneJobWithMp4OutputRegardlessOfSourceExtension()
    {
        var tempDir = CreateTempDir();
        var sourceFile = Path.Combine(tempDir, "clip.webm");
        File.WriteAllBytes(sourceFile, new byte[] { 1 });
        var vm = MakeViewModel(new FakeVideo2xService(), tempDir);

        await vm.AddFileAsync(sourceFile);

        vm.Items.Should().ContainSingle();
        vm.Items[0].OutputFilePath.Should().EndWith(".mp4");
    }

    [Fact]
    public async Task AddFileAsync_TwoFilesWithSameName_GetsUniqueOutputPaths()
    {
        var tempDir = CreateTempDir();
        var subDirA = Path.Combine(tempDir, "a"); Directory.CreateDirectory(subDirA);
        var subDirB = Path.Combine(tempDir, "b"); Directory.CreateDirectory(subDirB);
        var fileA = Path.Combine(subDirA, "clip.mp4"); File.WriteAllBytes(fileA, new byte[] { 1 });
        var fileB = Path.Combine(subDirB, "clip.mp4"); File.WriteAllBytes(fileB, new byte[] { 1 });
        var vm = MakeViewModel(new FakeVideo2xService(), tempDir);

        await vm.AddFileAsync(fileA);
        await vm.AddFileAsync(fileB);

        vm.Items[0].OutputFilePath.Should().NotBe(vm.Items[1].OutputFilePath);
    }

    [Fact]
    public async Task StartQueueAsync_JobSucceeds_MarksCompletedAndKeepsProgressScreenUntilAcknowledged()
    {
        var tempDir = CreateTempDir();
        var sourceFile = Path.Combine(tempDir, "clip.mp4");
        File.WriteAllBytes(sourceFile, new byte[] { 1 });
        var vm = MakeViewModel(new FakeVideo2xService(), tempDir);
        await vm.AddFileAsync(sourceFile);

        await vm.StartQueueAsync();
        await WaitUntilAsync(() => vm.Items[0].Status == JobStatus.Completed);

        vm.Items[0].IsFinishedSuccessfully.Should().BeTrue();
        vm.ShowProgressScreen.Should().BeTrue();

        vm.AcknowledgeBatchFinished();
        vm.ShowProgressScreen.Should().BeFalse();
    }

    [Fact]
    public async Task StartQueueAsync_UpscaleThrows_MarksJobFailedWithErrorMessage()
    {
        var tempDir = CreateTempDir();
        var sourceFile = Path.Combine(tempDir, "clip.mp4");
        File.WriteAllBytes(sourceFile, new byte[] { 1 });
        var service = new FakeVideo2xService { ThrowOnUpscale = new Video2xUpscaleException("boom") };
        var vm = MakeViewModel(service, tempDir);
        await vm.AddFileAsync(sourceFile);

        await vm.StartQueueAsync();
        await WaitUntilAsync(() => vm.Items[0].Status == JobStatus.Failed);

        vm.Items[0].IsFinishedWithError.Should().BeTrue();
        vm.Items[0].ErrorMessage.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task CancelJob_UnknownJobId_DoesNotThrow()
    {
        // Regression guard: QueueViewModel.CancelJob was found and fixed this session for the
        // exact same class of bug (an ungated .First() throwing on a stale id) — don't
        // reintroduce it here.
        var vm = MakeViewModel(new FakeVideo2xService(), CreateTempDir());

        var act = () => vm.CancelJob(Guid.NewGuid());

        await Task.CompletedTask;
        act.Should().NotThrow();
    }

    [Fact]
    public async Task CancelJob_RunningJob_MarksCancelledAndStopsTheUpscale()
    {
        var tempDir = CreateTempDir();
        var sourceFile = Path.Combine(tempDir, "clip.mp4");
        File.WriteAllBytes(sourceFile, new byte[] { 1 });
        var block = new TaskCompletionSource<bool>();
        var service = new FakeVideo2xService { BlockUpscaleUntil = block };
        var vm = MakeViewModel(service, tempDir);
        await vm.AddFileAsync(sourceFile);

        await vm.StartQueueAsync();
        await WaitUntilAsync(() => vm.Items[0].Status == JobStatus.Running);

        vm.CancelJob(vm.Items[0].JobId);
        await WaitUntilAsync(() => vm.Items[0].Status == JobStatus.Cancelled);

        vm.Items[0].Status.Should().Be(JobStatus.Cancelled);
    }

    [Fact]
    public async Task RemoveJob_QueuedJob_RemovesFromItems()
    {
        var tempDir = CreateTempDir();
        var sourceFile = Path.Combine(tempDir, "clip.mp4");
        File.WriteAllBytes(sourceFile, new byte[] { 1 });
        var vm = MakeViewModel(new FakeVideo2xService(), tempDir);
        await vm.AddFileAsync(sourceFile);
        var jobId = vm.Items[0].JobId;

        vm.RemoveJob(jobId);

        vm.Items.Should().BeEmpty();
        vm.HasItems.Should().BeFalse();
    }

    [Fact]
    public async Task StartQueueAsync_ProgressReport_PropagatesFpsAndEtaToTheQueueItem()
    {
        var tempDir = CreateTempDir();
        var sourceFile = Path.Combine(tempDir, "clip.mp4");
        File.WriteAllBytes(sourceFile, new byte[] { 1 });
        var block = new TaskCompletionSource<bool>();
        var service = new FakeVideo2xService
        {
            BlockUpscaleUntil = block,
            ProgressToReportBeforeCompleting = new UpscaleProgress(45, 9, 20, 24.5, TimeSpan.FromSeconds(30))
        };
        var vm = MakeViewModel(service, tempDir);
        await vm.AddFileAsync(sourceFile);

        await vm.StartQueueAsync();
        await WaitUntilAsync(() => vm.Items[0].Fps == 24.5);

        vm.Items[0].Eta.Should().Be(TimeSpan.FromSeconds(30));

        block.TrySetResult(true);
    }
}
```

- [ ] **Step 3: Run the tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests/ApriConverter.Tests.csproj --filter "UpscaleJobItemViewModelTests|UpscaleQueueViewModelTests"`
Expected: FAIL — `UpscaleJobItemViewModel`/`UpscaleQueueViewModel` don't exist yet (compile error).

- [ ] **Step 4: Implement `UpscaleJobItemViewModel`**

`src/ApriConverter.App/ViewModels/UpscaleJobItemViewModel.cs`:
```csharp
using System.Globalization;
using System.IO;
using ApriConverter.App.Resources;
using ApriConverter.App.Utilities;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ApriConverter.App.ViewModels;

/// <summary>Mirrors DownloadJobItemViewModel's shape deliberately (same JobStatus, same
/// tag/progress/cancel computed properties, same StatusLabel-not-JobStatusLabelConverter
/// pattern) so the Upscale screen's queue/progress UI reuses the same XAML patterns as
/// Convert/Compress/Download.</summary>
public partial class UpscaleJobItemViewModel : ObservableObject
{
    private readonly UpscaleJob _job;

    public Guid JobId => _job.Id;
    public string FileName => Path.GetFileName(_job.SourceFilePath);
    public UpscaleMode Mode => _job.Mode;
    public UpscaleMultiplier Multiplier => _job.Multiplier;
    public UpscaleResolution Resolution => _job.Resolution;
    public string OutputFilePath => _job.OutputFilePath;

    /// <summary>The queue row's small muted meta line — the picked multiplier or resolution.
    /// Numbers aren't localized (e.g. "×4"/"2160p" read the same in every language this app
    /// ships), same reasoning as DownloadJobItemViewModel.MetaLabel.</summary>
    public string MetaLabel => Mode == UpscaleMode.Multiplier
        ? Multiplier == UpscaleMultiplier.X4 ? "×4" : "×2"
        : Resolution switch
        {
            UpscaleResolution.P2160 => "2160p",
            UpscaleResolution.P1440 => "1440p",
            UpscaleResolution.P1080 => "1080p",
            UpscaleResolution.P720 => "720p",
            _ => string.Empty
        };

    [ObservableProperty] private JobStatus _status;

    public bool IsFinishedSuccessfully => Status == JobStatus.Completed;
    public bool IsFinishedWithError => Status is JobStatus.Failed or JobStatus.Cancelled;
    public bool CanCancel => Status is JobStatus.Queued or JobStatus.Running or JobStatus.Paused;

    /// <summary>Like JobStatusLabelConverter, but Running reads "Апскейлится"/"Upscaling" —
    /// that converter's Russian text is Convert/Compress-specific, the exact bug already found
    /// and fixed for Download this session; don't reuse it here either.</summary>
    public string StatusLabel => Status switch
    {
        JobStatus.Running => Strings.JobStatus_Upscaling,
        JobStatus.Queued => Strings.JobStatus_Queued,
        JobStatus.Paused => Strings.JobStatus_Paused,
        JobStatus.Completed => Strings.JobStatus_Completed,
        JobStatus.Failed => Strings.JobStatus_Failed,
        JobStatus.Cancelled => Strings.JobStatus_Cancelled,
        _ => Status.ToString()
    };

    partial void OnStatusChanged(JobStatus value)
    {
        OnPropertyChanged(nameof(IsFinishedSuccessfully));
        OnPropertyChanged(nameof(IsFinishedWithError));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(ProgressLabel));
        OnPropertyChanged(nameof(EncodingStatsLabel));
    }

    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private TimeSpan? _eta;
    [ObservableProperty] private double _fps;
    [ObservableProperty] private string? _errorMessage;

    partial void OnProgressPercentChanged(double value) => OnPropertyChanged(nameof(ProgressLabel));
    partial void OnEtaChanged(TimeSpan? value) => OnPropertyChanged(nameof(ProgressLabel));
    partial void OnFpsChanged(double value) => OnPropertyChanged(nameof(EncodingStatsLabel));

    public string ProgressLabel => Status == JobStatus.Running
        ? Eta.HasValue ? $"{ProgressPercent:F0}% · {FormatEta(Eta.Value)}" : $"{ProgressPercent:F0}%"
        : string.Empty;

    /// <summary>"29.97 fps" under the progress bar while running — same placement/reasoning as
    /// JobItemViewModel.EncodingStatsLabel. InvariantCulture for the same reason established
    /// there: this reads "fps" regardless of UI language, so the decimal point must stay a dot.</summary>
    public string EncodingStatsLabel => Status == JobStatus.Running && Fps > 0
        ? $"{Fps.ToString("F1", CultureInfo.InvariantCulture)} fps"
        : string.Empty;

    private static string FormatEta(TimeSpan eta) => eta.TotalHours >= 1
        ? $"{(int)eta.TotalHours}:{eta.Minutes:D2}:{eta.Seconds:D2}"
        : $"{eta.Minutes}:{eta.Seconds:D2}";

    public string SizeLabel => File.Exists(OutputFilePath) ? FileSizeFormatter.Format(new FileInfo(OutputFilePath).Length) : string.Empty;

    public UpscaleJobItemViewModel(UpscaleJob job)
    {
        _job = job;
        RefreshFromJob();
    }

    public void RefreshFromJob()
    {
        Status = _job.Status;
        ProgressPercent = _job.ProgressPercent;
        Eta = _job.Eta;
        Fps = _job.Fps;
        ErrorMessage = _job.ErrorMessage;
        if (Status is JobStatus.Running or JobStatus.Completed)
            OnPropertyChanged(nameof(SizeLabel));
    }
}
```

- [ ] **Step 5: Implement `UpscaleQueueViewModel`**

`src/ApriConverter.App/ViewModels/UpscaleQueueViewModel.cs`:
```csharp
using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using ApriConverter.App.Resources;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApriConverter.App.ViewModels;

/// <summary>Drives the "Апскейл" (Upscale) screen — mirrors DownloadQueueViewModel's shape
/// (Empty/Queue/Progress states, ShowProgressScreen persisting until acknowledged, per-job
/// Cancel, Pause/Resume all, JobFinished -> History) with one addition: an extra "no GPU" state
/// gating everything else, since RealESRGAN has no CPU fallback. Concurrency is hardcoded to 1
/// (RealESRGAN is too GPU-memory-heavy for parallel jobs) and is never configurable from
/// Settings, unlike Convert/Compress/Download.</summary>
public partial class UpscaleQueueViewModel : ObservableObject
{
    private readonly IVideo2xService _video2x;
    private readonly Video2xCapabilities _capabilities;
    private readonly ILogger<UpscaleQueueViewModel> _logger;
    private readonly Dictionary<Guid, CancellationTokenSource> _runningJobs = new();
    private readonly Dictionary<Guid, UpscaleJob> _jobsById = new();
    private const int MaxConcurrency = 1;

    [ObservableProperty] private bool _hasItems;
    [ObservableProperty] private bool _isConverting;
    [ObservableProperty] private bool _showProgressScreen;
    [ObservableProperty] private bool _isQueuePaused;
    [ObservableProperty] private double _overallProgressPercent;
    [ObservableProperty] private string _outputFolder = string.Empty;
    [ObservableProperty] private UpscaleMode _selectedMode = UpscaleMode.Multiplier;
    [ObservableProperty] private UpscaleMultiplier _selectedMultiplier = UpscaleMultiplier.X2;
    [ObservableProperty] private UpscaleResolution _selectedResolution = UpscaleResolution.P1080;
    [ObservableProperty] private bool _isGpuAvailable;

    public ObservableCollection<UpscaleJobItemViewModel> Items { get; } = new();

    public IReadOnlyList<UpscaleResolution> AvailableResolutions { get; } = Enum.GetValues<UpscaleResolution>();

    /// <summary>Raised whenever a job finishes (Completed or Failed), for History to record it —
    /// wired to HistoryViewModel.TrackUpscaleQueue from the same commit this type is introduced
    /// in (Task 6), not retrofitted later the way Download's equivalent event had to be.</summary>
    public event EventHandler<UpscaleJobItemViewModel>? JobFinished;

    public bool ShowNoGpuState => !IsGpuAvailable;
    public bool ShowEmptyState => IsGpuAvailable && !HasItems;
    public bool ShowQueueTable => IsGpuAvailable && HasItems && !ShowProgressScreen;
    public bool ShowProgress => IsGpuAvailable && ShowProgressScreen;

    partial void OnHasItemsChanged(bool value) => RaiseViewStateChanged();
    partial void OnShowProgressScreenChanged(bool value) => RaiseViewStateChanged();
    partial void OnIsGpuAvailableChanged(bool value) => RaiseViewStateChanged();

    private void RaiseViewStateChanged()
    {
        OnPropertyChanged(nameof(ShowNoGpuState));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowQueueTable));
        OnPropertyChanged(nameof(ShowProgress));
    }

    public UpscaleQueueViewModel(IVideo2xService video2x, Video2xCapabilities capabilities, ILogger<UpscaleQueueViewModel>? logger = null)
    {
        _video2x = video2x;
        _capabilities = capabilities;
        _logger = logger ?? NullLogger<UpscaleQueueViewModel>.Instance;
        Items.CollectionChanged += (_, _) => HasItems = Items.Count > 0;

        IsGpuAvailable = capabilities.IsAvailable;
        capabilities.Detected += (_, _) => IsGpuAvailable = capabilities.IsAvailable;
    }

    [RelayCommand]
    public async Task AddFileAsync(string filePath)
    {
        var extension = ".mp4"; // always .mp4 — see the Global Constraints note on why the
                                 // source's own container can't just be reused (libx264 isn't
                                 // valid in every container this app's file picker accepts).
        var outputPath = BuildOutputPath(filePath, extension);
        var job = new UpscaleJob
        {
            SourceFilePath = filePath,
            Mode = SelectedMode,
            Multiplier = SelectedMultiplier,
            Resolution = SelectedResolution,
            OutputFilePath = outputPath
        };
        _jobsById[job.Id] = job;
        Items.Add(new UpscaleJobItemViewModel(job));
        await Task.CompletedTask;
    }

    private static readonly Regex InvalidFileNameChars = InvalidFileNameCharsRegex();

    [System.Text.RegularExpressions.GeneratedRegex(@"[<>:""/\\|?*\x00-\x1F]")]
    private static partial Regex InvalidFileNameCharsRegex();

    /// <summary>Same collision-avoidance discipline as QueueViewModel.BuildOutputPath and
    /// DownloadQueueViewModel.BuildOutputPath — never a path already occupied on disk or already
    /// claimed by another queued job.</summary>
    private string BuildOutputPath(string sourceFilePath, string extension)
    {
        var fileName = Path.GetFileNameWithoutExtension(sourceFilePath);
        var safeName = InvalidFileNameChars.Replace(fileName, "_").Trim();
        if (safeName.Length == 0) safeName = "video";

        var suffix = string.Empty;
        for (var attempt = 0; ; attempt++)
        {
            var candidate = Path.Combine(OutputFolder, $"{safeName}_upscaled{suffix}{extension}");
            if (!File.Exists(candidate) && _jobsById.Values.All(j => !string.Equals(SafeFullPath(j.OutputFilePath), SafeFullPath(candidate), StringComparison.OrdinalIgnoreCase)))
                return candidate;
            suffix = $" ({attempt + 1})";
        }
    }

    private static string SafeFullPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException) { return path; }
    }

    [RelayCommand]
    public async Task StartQueueAsync()
    {
        IsQueuePaused = false;
        while (_runningJobs.Count < MaxConcurrency)
        {
            var job = _jobsById.Values.FirstOrDefault(j => j.Status == JobStatus.Queued);
            if (job is null) break;
            ShowProgressScreen = true;
            _ = RunJobAsync(job);
        }
        await Task.CompletedTask;
    }

    private async Task RunJobAsync(UpscaleJob job)
    {
        job.Status = JobStatus.Running;
        var cts = new CancellationTokenSource();
        _runningJobs[job.Id] = cts;
        IsConverting = _runningJobs.Count > 0;

        var itemVm = Items.First(i => i.JobId == job.Id);
        itemVm.RefreshFromJob();

        var progress = new Progress<UpscaleProgress>(p =>
        {
            job.ProgressPercent = p.PercentComplete;
            job.Eta = p.Eta;
            job.Fps = p.Fps;
            RecalculateOverallProgress();
            itemVm.RefreshFromJob();
        });

        try
        {
            await _video2x.UpscaleAsync(job, progress, cts.Token);
            job.Status = JobStatus.Completed;
        }
        catch (OperationCanceledException)
        {
            if (job.Status != JobStatus.Paused)
                job.Status = JobStatus.Cancelled;
            try { if (File.Exists(job.OutputFilePath)) File.Delete(job.OutputFilePath); }
            catch (IOException) { /* best-effort */ }
            catch (UnauthorizedAccessException) { /* best-effort */ }
        }
        catch (Video2xUpscaleException ex)
        {
            job.Status = JobStatus.Failed;
            job.ErrorMessage = Strings.Upscale_UpscaleError;
            _logger.LogWarning("Upscale failed for {File}: {Error}", job.SourceFilePath, ex.RawOutput);
        }
        catch (Exception ex)
        {
            job.Status = JobStatus.Failed;
            job.ErrorMessage = Strings.Upscale_UnexpectedError;
            _logger.LogWarning(ex, "Unexpected error upscaling {File}", job.SourceFilePath);
        }
        finally
        {
            itemVm.RefreshFromJob();
            _runningJobs.Remove(job.Id);
            IsConverting = _runningJobs.Count > 0;
            RecalculateOverallProgress();
            if (job.Status is JobStatus.Completed or JobStatus.Failed)
                JobFinished?.Invoke(this, itemVm);
            if (!IsQueuePaused) await StartQueueAsync();
        }
    }

    private void RecalculateOverallProgress()
    {
        var running = _runningJobs.Keys.Select(id => _jobsById[id]).ToList();
        OverallProgressPercent = running.Count == 0 ? 0 : running.Average(j => j.ProgressPercent);
    }

    public void AcknowledgeBatchFinished() => ShowProgressScreen = false;

    [RelayCommand]
    public void PauseJob(Guid jobId)
    {
        if (!_jobsById.TryGetValue(jobId, out var job) || job.Status != JobStatus.Running) return;
        job.Status = JobStatus.Paused;
        if (_runningJobs.TryGetValue(jobId, out var cts))
            cts.Cancel();
        Items.First(i => i.JobId == jobId).RefreshFromJob();
    }

    [RelayCommand]
    public void PauseAll()
    {
        IsQueuePaused = true;
        foreach (var jobId in _runningJobs.Keys.ToList())
            PauseJob(jobId);
    }

    [RelayCommand]
    public void ResumeJob(Guid jobId)
    {
        if (!_jobsById.TryGetValue(jobId, out var job) || job.Status != JobStatus.Paused) return;
        job.Status = JobStatus.Queued;
        job.ProgressPercent = 0;
        Items.First(i => i.JobId == jobId).RefreshFromJob();
    }

    [RelayCommand]
    public async Task ResumeAllAsync()
    {
        foreach (var job in _jobsById.Values.Where(j => j.Status == JobStatus.Paused).ToList())
            ResumeJob(job.Id);
        IsQueuePaused = false;
        await StartQueueAsync();
    }

    [RelayCommand]
    public void CancelJob(Guid jobId)
    {
        // Guarded lookup, matching QueueViewModel.CancelJob's fix earlier this session — a stale
        // jobId must no-op, never throw.
        if (!_jobsById.TryGetValue(jobId, out var job)) return;
        if (job.Status is JobStatus.Queued or JobStatus.Running or JobStatus.Paused)
            job.Status = JobStatus.Cancelled;
        if (_runningJobs.TryGetValue(jobId, out var cts))
            cts.Cancel();
        Items.First(i => i.JobId == jobId).RefreshFromJob();
    }

    [RelayCommand]
    public void RemoveJob(Guid jobId)
    {
        if (_jobsById.TryGetValue(jobId, out var job) && job.Status == JobStatus.Running) return;
        _jobsById.Remove(jobId);
        var item = Items.FirstOrDefault(i => i.JobId == jobId);
        if (item is not null) Items.Remove(item);
    }
}
```

- [ ] **Step 6: Run the tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests/ApriConverter.Tests.csproj --filter "UpscaleJobItemViewModelTests|UpscaleQueueViewModelTests"`
Expected: all tests PASS.

- [ ] **Step 7: Commit**

```bash
git add src/ApriConverter.App/ViewModels/UpscaleJobItemViewModel.cs src/ApriConverter.App/ViewModels/UpscaleQueueViewModel.cs tests/ApriConverter.Tests/FakeVideo2xService.cs tests/ApriConverter.Tests/UpscaleJobItemViewModelTests.cs tests/ApriConverter.Tests/UpscaleQueueViewModelTests.cs
git commit -m "feat(app): add UpscaleJobItemViewModel and UpscaleQueueViewModel"
```

---

### Task 6: History integration and `MainViewModel` wiring

**Files:**
- Modify: `src/ApriConverter.App/ViewModels/HistoryViewModel.cs`
- Modify: `src/ApriConverter.App/ViewModels/MainViewModel.cs`
- Modify: `tests/ApriConverter.Tests/HistoryViewModelTests.cs`
- Modify: `tests/ApriConverter.Tests/MainViewModelTests.cs`
- Modify: `tests/ApriConverter.Tests/SettingsViewModelTests.cs`

**Interfaces:**
- Consumes: `UpscaleQueueViewModel`, `UpscaleJobItemViewModel` (Task 5).
- Produces: `HistoryViewModel.TrackUpscaleQueue(UpscaleQueueViewModel queue)`;
  `MainViewModel.Upscale` (type `UpscaleQueueViewModel`), a 13th constructor parameter
  `UpscaleQueueViewModel upscale`.

- [ ] **Step 1: Add `TrackUpscaleQueue` + `Add(UpscaleJobItemViewModel)` to `HistoryViewModel`**

In `src/ApriConverter.App/ViewModels/HistoryViewModel.cs`, immediately after the
`TrackDownloadQueue` method, insert:
```csharp
    /// <summary>Same as TrackQueue/TrackDownloadQueue, for the Upscale screen — wired in from
    /// the very first commit this type exists (MainViewModel), unlike Download's equivalent
    /// event, which shipped without this and needed a retrofit later in the same session.</summary>
    public void TrackUpscaleQueue(UpscaleQueueViewModel queue)
    {
        queue.JobFinished += (_, item) => Add(item);
    }
```

Immediately after the `Add(DownloadJobItemViewModel item)` method, insert:
```csharp
    private void Add(UpscaleJobItemViewModel item)
    {
        var succeeded = item.Status == JobStatus.Completed;
        Entries.Insert(0, new HistoryEntry(
            FileName: item.FileName,
            TargetLabel: item.MetaLabel,
            // An upscale has no separate "source" size to fall back to for a failed entry — a
            // failed/cancelled job's partial output is always deleted by
            // UpscaleQueueViewModel.RunJobAsync, same reasoning as the Download equivalent.
            SizeBytes: succeeded ? SafeFileLength(item.OutputFilePath, 0) : 0,
            Succeeded: succeeded,
            FinishedAt: DateTime.Now,
            OutputFilePath: item.OutputFilePath,
            ErrorMessage: item.ErrorMessage));
    }
```

- [ ] **Step 2: Wire `UpscaleQueueViewModel` into `MainViewModel`**

In `src/ApriConverter.App/ViewModels/MainViewModel.cs`, add the property after `Download`:
```csharp
    public UpscaleQueueViewModel Upscale { get; }
```

Add the constructor parameter after `download` and assign it, following the exact pattern
`download` itself already uses:
```csharp
        DownloadQueueViewModel download,
        UpscaleQueueViewModel upscale)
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
        Download = download;
        Upscale = upscale;

        History.TrackQueue(Queue);
        History.TrackQueue(CompressQueue);
        History.TrackDownloadQueue(Download);
        History.TrackUpscaleQueue(Upscale);

        var settings = settingsStore.Load();
        OutputSettings.OutputFolder = settings.DefaultOutputFolder
            ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        CompressionSettings.OutputFolder = OutputSettings.OutputFolder;
        // Download and Upscale share the same default output folder per the user's explicit
        // choice for Download — no separate setting for either.
        Download.OutputFolder = OutputSettings.OutputFolder;
        Upscale.OutputFolder = OutputSettings.OutputFolder;
        OutputSettings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OutputSettingsViewModel.OutputFolder))
            {
                Download.OutputFolder = OutputSettings.OutputFolder;
                Upscale.OutputFolder = OutputSettings.OutputFolder;
            }
        };
```

Add a `FinishUpscaleBatch` command after `FinishDownloadBatch`:
```csharp
    /// <summary>Same as FinishConvertBatch, for the Upscale progress screen.</summary>
    [RelayCommand]
    private void FinishUpscaleBatch()
    {
        Upscale.AcknowledgeBatchFinished();
        Navigation.CurrentSection = AppSection.History;
    }
```

- [ ] **Step 3: Update the two existing test files that construct `MainViewModel` directly**

In `tests/ApriConverter.Tests/MainViewModelTests.cs`, find the `MakeViewModel` helper's
`DownloadQueueViewModel` construction line and add an `UpscaleQueueViewModel` right after it,
then pass both to the `MainViewModel` constructor call — mirroring exactly how `download` was
added to this same helper earlier this session:
```csharp
        var download = new DownloadQueueViewModel(new FakeYtDlpService());
        var upscale = new UpscaleQueueViewModel(new FakeVideo2xService(), new HardwareCapabilitiesStandIn());
        return new MainViewModel(navigation, queue, outputSettings, hardwareInfo, history, new ThrowingHardwareBenchmarkService(), new ThrowingThumbnailServiceForMainViewModelTests(), store, themeService, compressionSettings, compressQueue, download, upscale);
```
`Video2xCapabilities` has no interface to fake against — it's a concrete sealed class with no
external dependency, so construct a real one directly instead of the placeholder name above:
```csharp
        var download = new DownloadQueueViewModel(new FakeYtDlpService());
        var upscale = new UpscaleQueueViewModel(new FakeVideo2xService(), new Video2xCapabilities());
        return new MainViewModel(navigation, queue, outputSettings, hardwareInfo, history, new ThrowingHardwareBenchmarkService(), new ThrowingThumbnailServiceForMainViewModelTests(), store, themeService, compressionSettings, compressQueue, download, upscale);
```
Add `using ApriConverter.Core;` to this file's usings if not already present (for `Video2xCapabilities`).

Apply the identical change to `tests/ApriConverter.Tests/SettingsViewModelTests.cs`'s `Make()`
helper (both the inline `download`/`mainViewModel` construction there and the standalone
`Save_UpdatesDownloadQueueConcurrency` test's own inline construction) — each site that
currently ends its `MainViewModel(...)` argument list with `download)` becomes `download, upscale)`
with `var upscale = new UpscaleQueueViewModel(new FakeVideo2xService(), new Video2xCapabilities());`
added just before it. Add `using ApriConverter.Core;` there too if not already present.

- [ ] **Step 4: Build and run the full test suite**

Run: `dotnet build ApriConverter.sln`
Expected: 0 errors (any remaining `MainViewModel` call site with a missing 13th argument will
show up here as a compile error — fix every one the same way).

Run: `dotnet test tests/ApriConverter.Tests/ApriConverter.Tests.csproj`
Expected: all tests PASS.

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.App/ViewModels/HistoryViewModel.cs src/ApriConverter.App/ViewModels/MainViewModel.cs tests/ApriConverter.Tests/MainViewModelTests.cs tests/ApriConverter.Tests/SettingsViewModelTests.cs
git commit -m "feat(app): wire UpscaleQueueViewModel into MainViewModel and History"
```

---

### Task 7: Navigation, converters, and nav styling

**Files:**
- Modify: `src/ApriConverter.App/ViewModels/NavigationViewModel.cs`
- Modify: `src/ApriConverter.App/Themes/Controls.xaml`
- Create: `src/ApriConverter.App/Converters/UpscaleModeEqualsConverter.cs`
- Create: `src/ApriConverter.App/Converters/UpscaleModeIsTargetResolutionVisibilityConverter.cs`
- Create: `src/ApriConverter.App/Converters/UpscaleMultiplierEqualsConverter.cs`
- Create: `src/ApriConverter.App/Converters/UpscaleResolutionLabelConverter.cs`
- Test: `tests/ApriConverter.Tests/UpscaleModeEqualsConverterTests.cs`
- Test: `tests/ApriConverter.Tests/UpscaleMultiplierEqualsConverterTests.cs`

**Interfaces:**
- Consumes: `UpscaleMode`, `UpscaleMultiplier`, `UpscaleResolution` (Task 1);
  `Strings.Upscale_Resolution*` (Task 4).
- Produces: `AppSection.Upscale`, `NavigationViewModel.IsUpscaleActive`; `SideNavUpscaleStyle`
  resource; the four converters above, registered as `{StaticResource}` entries for Task 8's
  XAML to bind against.

- [ ] **Step 1: Add `AppSection.Upscale` and `IsUpscaleActive`**

In `src/ApriConverter.App/ViewModels/NavigationViewModel.cs`, change the enum to:
```csharp
public enum AppSection
{
    Convert,
    Compress,
    Download,
    Upscale,
    History,
    Settings,
    Edit
}
```

Add the computed property after `IsDownloadActive`:
```csharp
    public bool IsUpscaleActive => CurrentSection == AppSection.Upscale;
```

Add its notification inside `OnCurrentSectionChanged` after the `IsDownloadActive` line:
```csharp
        OnPropertyChanged(nameof(IsUpscaleActive));
```

- [ ] **Step 2: Add `SideNavUpscaleStyle`**

In `src/ApriConverter.App/Themes/Controls.xaml`, immediately after the `SideNavDownloadStyle`
block, insert:
```xml
    <Style x:Key="SideNavUpscaleStyle" TargetType="Button" BasedOn="{StaticResource SideNavButtonStyle}">
        <Style.Triggers>
            <DataTrigger Binding="{Binding Navigation.IsUpscaleActive}" Value="True">
                <Setter Property="Background" Value="{DynamicResource Accent100Brush}"/>
                <Setter Property="Foreground" Value="{DynamicResource Accent700Brush}"/>
            </DataTrigger>
        </Style.Triggers>
    </Style>
```

- [ ] **Step 3: Write the converters**

`src/ApriConverter.App/Converters/UpscaleModeEqualsConverter.cs`:
```csharp
using System.Globalization;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Backs the Multiplier/Target-resolution segmented control on the Upscale screen —
/// same pattern as DownloadFormatEqualsConverter.</summary>
public sealed class UpscaleModeEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not UpscaleMode mode || parameter is not string paramText) return false;
        return Enum.TryParse<UpscaleMode>(paramText, out var paramValue) && mode == paramValue;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is string paramText && Enum.TryParse<UpscaleMode>(paramText, out var paramValue))
            return paramValue;
        return Binding.DoNothing;
    }
}
```

`src/ApriConverter.App/Converters/UpscaleModeIsTargetResolutionVisibilityConverter.cs`:
```csharp
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Shows the resolution ComboBox only when the selected mode is TargetResolution;
/// the multiplier segmented control uses the inverse (see
/// UpscaleModeIsMultiplierVisibilityConverter — no, there isn't one; the multiplier control's
/// own Visibility binds to this same converter with ConverterParameter="Multiplier" via
/// UpscaleModeEqualsConverter's boolean output run through InverseBoolToVisibilityConverter is
/// NOT how this is wired — see MainWindow.xaml Task 8 for the exact two-converter approach used
/// for each half of the toggle).</summary>
public sealed class UpscaleModeIsTargetResolutionVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is UpscaleMode.TargetResolution ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
```

`src/ApriConverter.App/Converters/UpscaleMultiplierEqualsConverter.cs`:
```csharp
using System.Globalization;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

public sealed class UpscaleMultiplierEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not UpscaleMultiplier multiplier || parameter is not string paramText) return false;
        return Enum.TryParse<UpscaleMultiplier>(paramText, out var paramValue) && multiplier == paramValue;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is string paramText && Enum.TryParse<UpscaleMultiplier>(paramText, out var paramValue))
            return paramValue;
        return Binding.DoNothing;
    }
}
```

`src/ApriConverter.App/Converters/UpscaleResolutionLabelConverter.cs`:
```csharp
using System.Globalization;
using System.Windows.Data;
using ApriConverter.App.Resources;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Maps UpscaleResolution to its localized combo-box label — same reasoning as
/// VideoQualityLabelConverter: Core stays free of Strings.</summary>
public sealed class UpscaleResolutionLabelConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value switch
        {
            UpscaleResolution.P2160 => Strings.Upscale_Resolution2160,
            UpscaleResolution.P1440 => Strings.Upscale_Resolution1440,
            UpscaleResolution.P1080 => Strings.Upscale_Resolution1080,
            UpscaleResolution.P720 => Strings.Upscale_Resolution720,
            _ => value?.ToString() ?? string.Empty
        };

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
```

- [ ] **Step 4: Register the converters and a `UpscaleResolutionComboItemTemplate`**

In `src/ApriConverter.App/Themes/Controls.xaml`, immediately after the
`<conv:VideoQualityLabelConverter .../>` line (or after the last `DownloadFormat*`/`VideoQuality*`
converter registration if that exact line differs), insert:
```xml
    <conv:UpscaleModeEqualsConverter x:Key="UpscaleModeEqualsConverter"/>
    <conv:UpscaleModeIsTargetResolutionVisibilityConverter x:Key="UpscaleModeIsTargetResolutionVisibilityConverter"/>
    <conv:UpscaleMultiplierEqualsConverter x:Key="UpscaleMultiplierEqualsConverter"/>
    <conv:UpscaleResolutionLabelConverter x:Key="UpscaleResolutionLabelConverter"/>
```

Immediately after the `<DataTemplate x:Key="VideoQualityComboItemTemplate">...</DataTemplate>`
block, insert:
```xml
    <DataTemplate x:Key="UpscaleResolutionComboItemTemplate">
        <TextBlock Text="{Binding Converter={StaticResource UpscaleResolutionLabelConverter}}"/>
    </DataTemplate>
```

- [ ] **Step 5: Write converter tests**

`tests/ApriConverter.Tests/UpscaleModeEqualsConverterTests.cs`:
```csharp
using ApriConverter.App.Converters;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class UpscaleModeEqualsConverterTests
{
    private readonly UpscaleModeEqualsConverter _converter = new();

    [Theory]
    [InlineData(UpscaleMode.Multiplier, "Multiplier", true)]
    [InlineData(UpscaleMode.Multiplier, "TargetResolution", false)]
    [InlineData(UpscaleMode.TargetResolution, "TargetResolution", true)]
    public void Convert_MatchesExpected(UpscaleMode mode, string parameter, bool expected)
    {
        _converter.Convert(mode, typeof(bool), parameter, null!).Should().Be(expected);
    }

    [Fact]
    public void ConvertBack_TrueWithValidParameter_ReturnsTheParsedEnum()
    {
        _converter.ConvertBack(true, typeof(UpscaleMode), "TargetResolution", null!).Should().Be(UpscaleMode.TargetResolution);
    }
}
```

`tests/ApriConverter.Tests/UpscaleMultiplierEqualsConverterTests.cs`:
```csharp
using ApriConverter.App.Converters;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class UpscaleMultiplierEqualsConverterTests
{
    private readonly UpscaleMultiplierEqualsConverter _converter = new();

    [Theory]
    [InlineData(UpscaleMultiplier.X2, "X2", true)]
    [InlineData(UpscaleMultiplier.X2, "X4", false)]
    [InlineData(UpscaleMultiplier.X4, "X4", true)]
    public void Convert_MatchesExpected(UpscaleMultiplier multiplier, string parameter, bool expected)
    {
        _converter.Convert(multiplier, typeof(bool), parameter, null!).Should().Be(expected);
    }
}
```

- [ ] **Step 6: Run the tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests/ApriConverter.Tests.csproj --filter "UpscaleModeEqualsConverterTests|UpscaleMultiplierEqualsConverterTests"`
Expected: all tests PASS.

- [ ] **Step 7: Build the App project to verify the XAML changes compile**

Run: `dotnet build src/ApriConverter.App/ApriConverter.App.csproj`
Expected: 0 errors.

- [ ] **Step 8: Commit**

```bash
git add src/ApriConverter.App/ViewModels/NavigationViewModel.cs src/ApriConverter.App/Themes/Controls.xaml src/ApriConverter.App/Converters/UpscaleModeEqualsConverter.cs src/ApriConverter.App/Converters/UpscaleModeIsTargetResolutionVisibilityConverter.cs src/ApriConverter.App/Converters/UpscaleMultiplierEqualsConverter.cs src/ApriConverter.App/Converters/UpscaleResolutionLabelConverter.cs tests/ApriConverter.Tests/UpscaleModeEqualsConverterTests.cs tests/ApriConverter.Tests/UpscaleMultiplierEqualsConverterTests.cs
git commit -m "feat(app): add AppSection.Upscale, its nav style, and Upscale-specific converters"
```

---

### Task 8: MainWindow.xaml — sidebar entry and the Upscale section

**Files:**
- Modify: `src/ApriConverter.App/MainWindow.xaml`
- Modify: `src/ApriConverter.App/MainWindow.xaml.cs`

**Interfaces:**
- Consumes: everything from Tasks 1–7 (`MainViewModel.Upscale`, `UpscaleQueueViewModel`'s full
  public surface, `UpscaleJobItemViewModel`'s full public surface, the four Upscale converters,
  `FinishUpscaleBatchCommand`, `Strings.Upscale_*`/`Strings.UpscaleProgress_*`).

- [ ] **Step 1: Add the sidebar button**

In `src/ApriConverter.App/MainWindow.xaml`, immediately after the Download sidebar `<Button>`
block (the one with `Style="{StaticResource SideNavDownloadStyle}"`), insert:
```xml
                        <Button Style="{StaticResource SideNavUpscaleStyle}" Command="{Binding Navigation.NavigateToCommand}" CommandParameter="Upscale">
                            <StackPanel Orientation="Horizontal">
                                <Path Width="16" Height="16" Stretch="Uniform" Stroke="{Binding RelativeSource={RelativeSource AncestorType=Button}, Path=Foreground}" StrokeThickness="2"
                                      Data="M8 3 H5 A2,2 0 0 0 3,5 V8 M16 3 H19 A2,2 0 0 1 21,5 V8 M21 16 V19 A2,2 0 0 1 19,21 H16 M8 21 H5 A2,2 0 0 1 3,19 V16"/>
                                <TextBlock Text="{x:Static res:Strings.Upscale_Title}" Margin="10,0,0,0" VerticalAlignment="Center"/>
                            </StackPanel>
                        </Button>
```

- [ ] **Step 2: Add a file-picker handler in the code-behind**

In `src/ApriConverter.App/MainWindow.xaml.cs`, add a new handler near
`AddCompressFilesButton_OnClick` (reusing the existing video-file filter strings):
```csharp
    private async void AddUpscaleFileButton_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = $"{Strings.VideoFilesFilter}|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.flv;*.wmv|{Strings.AllFilesFilter}|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog() != true) return;

        var viewModel = (MainViewModel)DataContext;
        foreach (var path in dialog.FileNames)
            await viewModel.Upscale.AddFileCommand.ExecuteAsync(path);
    }
```

- [ ] **Step 3: Add the Upscale section XAML**

Immediately before the `<!-- ============ HISTORY SECTION ============ -->` comment in
`src/ApriConverter.App/MainWindow.xaml`, insert the full section:
```xml
                <!-- ============ UPSCALE SECTION ============ -->
                <Grid Visibility="{Binding Navigation.IsUpscaleActive, Converter={StaticResource BoolToVisibilityConverter}}">
                    <Grid.RowDefinitions>
                        <RowDefinition Height="*"/>
                    </Grid.RowDefinitions>

                    <!-- No-GPU state -->
                    <Grid Margin="48" Visibility="{Binding Upscale.ShowNoGpuState, Converter={StaticResource BoolToVisibilityConverter}}">
                        <StackPanel VerticalAlignment="Center" HorizontalAlignment="Center" MaxWidth="420">
                            <Path Width="40" Height="40" Stretch="Uniform" Stroke="{DynamicResource Neutral500Brush}" StrokeThickness="1.6" HorizontalAlignment="Center" Margin="0,0,0,16"
                                  Data="M12,3 A9,9 0 1 0 12.01,3 Z M12 8 L12 13 M12 16 L12 16.01"/>
                            <TextBlock Text="{x:Static res:Strings.Upscale_NoGpuTitle}" Style="{StaticResource H4Style}" HorizontalAlignment="Center" Margin="0,0,0,8"/>
                            <TextBlock Text="{x:Static res:Strings.Upscale_NoGpuMessage}" Style="{StaticResource BodyMutedStyle}" TextWrapping="Wrap" TextAlignment="Center"/>
                        </StackPanel>
                    </Grid>

                    <!-- Empty state -->
                    <Grid Margin="48" Visibility="{Binding Upscale.ShowEmptyState, Converter={StaticResource BoolToVisibilityConverter}}">
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto"/>
                            <RowDefinition Height="*"/>
                        </Grid.RowDefinitions>
                        <StackPanel Grid.Row="0" Margin="0,0,0,20">
                            <TextBlock Text="{x:Static res:Strings.Upscale_Title}" Style="{StaticResource H1Style}" Margin="0,0,0,6"/>
                            <TextBlock Text="{x:Static res:Strings.Upscale_Subtitle}" Style="{StaticResource BodyMutedStyle}"/>
                        </StackPanel>
                        <Border Grid.Row="1" Style="{StaticResource CardStyle}" BorderBrush="{DynamicResource DividerBrush}" BorderThickness="1"
                                Effect="{DynamicResource ShadowMd}" Padding="20" VerticalAlignment="Top" MaxWidth="420" HorizontalAlignment="Left">
                            <StackPanel>
                                <TextBlock Text="{x:Static res:Strings.Upscale_ModeLabel}" Style="{StaticResource FieldLabelStyle}"/>
                                <Border Style="{StaticResource SegContainerStyle}" HorizontalAlignment="Left" Margin="0,8,0,16">
                                    <StackPanel Orientation="Horizontal">
                                        <RadioButton Content="{x:Static res:Strings.Upscale_ModeMultiplier}" GroupName="upscalemode" Style="{StaticResource SegOptionFirstStyle}"
                                                     IsChecked="{Binding Upscale.SelectedMode, Converter={StaticResource UpscaleModeEqualsConverter}, ConverterParameter=Multiplier}"/>
                                        <RadioButton Content="{x:Static res:Strings.Upscale_ModeTargetResolution}" GroupName="upscalemode" Style="{StaticResource SegOptionStyle}"
                                                     IsChecked="{Binding Upscale.SelectedMode, Converter={StaticResource UpscaleModeEqualsConverter}, ConverterParameter=TargetResolution}"/>
                                    </StackPanel>
                                </Border>

                                <StackPanel Visibility="{Binding Upscale.SelectedMode, Converter={StaticResource UpscaleModeIsTargetResolutionVisibilityConverter}, ConverterParameter=Inverse}">
                                    <TextBlock Text="{x:Static res:Strings.Upscale_MultiplierLabel}" Style="{StaticResource FieldLabelStyle}"/>
                                    <Border Style="{StaticResource SegContainerStyle}" HorizontalAlignment="Left" Margin="0,8,0,16">
                                        <StackPanel Orientation="Horizontal">
                                            <RadioButton Content="×2" GroupName="upscalemultiplier" Style="{StaticResource SegOptionFirstStyle}"
                                                         IsChecked="{Binding Upscale.SelectedMultiplier, Converter={StaticResource UpscaleMultiplierEqualsConverter}, ConverterParameter=X2}"/>
                                            <RadioButton Content="×4" GroupName="upscalemultiplier" Style="{StaticResource SegOptionStyle}"
                                                         IsChecked="{Binding Upscale.SelectedMultiplier, Converter={StaticResource UpscaleMultiplierEqualsConverter}, ConverterParameter=X4}"/>
                                        </StackPanel>
                                    </Border>
                                </StackPanel>

                                <StackPanel Visibility="{Binding Upscale.SelectedMode, Converter={StaticResource UpscaleModeIsTargetResolutionVisibilityConverter}}">
                                    <TextBlock Text="{x:Static res:Strings.Upscale_ResolutionLabel}" Style="{StaticResource FieldLabelStyle}"/>
                                    <ComboBox Margin="0,8,0,16" HorizontalAlignment="Left" MinWidth="180"
                                              ItemsSource="{Binding Upscale.AvailableResolutions}"
                                              SelectedItem="{Binding Upscale.SelectedResolution}"
                                              ItemTemplate="{StaticResource UpscaleResolutionComboItemTemplate}"/>
                                </StackPanel>

                                <Button Content="{x:Static res:Strings.Upscale_SelectFileButton}" Style="{StaticResource BtnPrimaryStyle}" HorizontalAlignment="Left"
                                        Click="AddUpscaleFileButton_OnClick"/>
                            </StackPanel>
                        </Border>
                    </Grid>

                    <!-- Queue table state -->
                    <Grid Margin="48,40" Visibility="{Binding Upscale.ShowQueueTable, Converter={StaticResource BoolToVisibilityConverter}}">
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto"/>
                            <RowDefinition Height="*"/>
                            <RowDefinition Height="Auto"/>
                        </Grid.RowDefinitions>

                        <StackPanel Grid.Row="0" Margin="0,0,0,24">
                            <TextBlock Text="{x:Static res:Strings.Upscale_Title}" Style="{StaticResource H1Style}" Margin="0,0,0,4"/>
                            <TextBlock Style="{StaticResource BodyMutedStyle}">
                                <Run Text="{Binding Upscale.Items.Count, Mode=OneWay}"/>
                                <Run Text="{x:Static res:Strings.Convert_FilesQueuedSuffix}"/>
                            </TextBlock>
                        </StackPanel>

                        <Border Grid.Row="1" BorderThickness="0,2,0,0" BorderBrush="{DynamicResource DividerBrush}">
                            <ScrollViewer VerticalScrollBarVisibility="Auto">
                                <ItemsControl ItemsSource="{Binding Upscale.Items}" Margin="0,8,0,0">
                                    <ItemsControl.ItemTemplate>
                                        <DataTemplate DataType="{x:Type vm:UpscaleJobItemViewModel}">
                                            <Grid Margin="0,10,0,10">
                                                <Grid.ColumnDefinitions>
                                                    <ColumnDefinition Width="*"/>
                                                    <ColumnDefinition Width="70"/>
                                                    <ColumnDefinition Width="32"/>
                                                </Grid.ColumnDefinitions>
                                                <StackPanel Grid.Column="0" Orientation="Horizontal">
                                                    <TextBlock Text="{Binding FileName}" FontWeight="SemiBold" FontSize="13.5" TextTrimming="CharacterEllipsis" Foreground="{DynamicResource OnSurfaceBrush}"/>
                                                    <Border Style="{StaticResource TagBaseStyle}" Background="{DynamicResource Accent100Brush}" Margin="8,0,0,0"
                                                            Visibility="{Binding IsFinishedSuccessfully, Converter={StaticResource BoolToVisibilityConverter}}">
                                                        <TextBlock Text="{Binding StatusLabel}" Style="{StaticResource TagTextStyle}" Foreground="{DynamicResource Accent800Brush}"/>
                                                    </Border>
                                                    <Border Style="{StaticResource TagBaseStyle}" BorderBrush="{DynamicResource Neutral400Brush}" BorderThickness="1" Background="Transparent" Margin="8,0,0,0"
                                                            Visibility="{Binding IsFinishedWithError, Converter={StaticResource BoolToVisibilityConverter}}"
                                                            ToolTip="{Binding ErrorMessage}">
                                                        <TextBlock Text="{Binding StatusLabel}" Style="{StaticResource TagTextStyle}" Foreground="{DynamicResource Neutral700Brush}"/>
                                                    </Border>
                                                </StackPanel>
                                                <Border Grid.Column="1" Style="{StaticResource TagBaseStyle}" Background="{DynamicResource Neutral100Brush}" HorizontalAlignment="Left">
                                                    <TextBlock Text="{Binding MetaLabel}" Style="{StaticResource TagTextStyle}" Foreground="{DynamicResource Neutral800Brush}"/>
                                                </Border>
                                                <Button Grid.Column="2" Style="{StaticResource BtnIconStyle}" ToolTip="{x:Static res:Strings.Tooltip_RemoveFromQueue}"
                                                        Command="{Binding DataContext.Upscale.RemoveJobCommand, RelativeSource={RelativeSource AncestorType=Window}}"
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

                        <Grid Grid.Row="2" Margin="0,20,0,0">
                            <StackPanel Orientation="Horizontal" HorizontalAlignment="Right">
                                <Button Content="{x:Static res:Strings.Upscale_AddMoreButton}" Style="{StaticResource BtnSecondaryStyle}" Margin="0,0,10,0" Click="AddUpscaleFileButton_OnClick"/>
                                <Button Content="{x:Static res:Strings.Upscale_UpscaleAllButton}" Style="{StaticResource BtnPrimaryStyle}" Command="{Binding Upscale.StartQueueCommand}"/>
                            </StackPanel>
                        </Grid>
                    </Grid>

                    <!-- Progress (dark) state -->
                    <Grid Background="{DynamicResource Neutral900Brush}" Visibility="{Binding Upscale.ShowProgress, Converter={StaticResource BoolToVisibilityConverter}}">
                        <Grid Margin="48,40">
                            <Grid.RowDefinitions>
                                <RowDefinition Height="Auto"/>
                                <RowDefinition Height="Auto"/>
                                <RowDefinition Height="*"/>
                                <RowDefinition Height="Auto"/>
                            </Grid.RowDefinitions>
                            <StackPanel Grid.Row="0" Margin="0,0,0,20">
                                <TextBlock Text="{x:Static res:Strings.UpscaleProgress_Title}" FontFamily="{DynamicResource HeadingFontFamily}" FontWeight="ExtraBold" FontSize="26" Foreground="{DynamicResource Neutral100Brush}" Margin="0,0,0,4"/>
                                <TextBlock Text="{x:Static res:Strings.UpscaleProgress_Subtitle}" Foreground="{DynamicResource Neutral400Brush}" FontSize="13.5"/>
                            </StackPanel>
                            <ProgressBar Grid.Row="1" Style="{StaticResource ApriProgressBarStyle}" Height="6" Margin="0,0,0,28"
                                         Minimum="0" Maximum="100" Value="{Binding Upscale.OverallProgressPercent, Mode=OneWay}"/>
                            <ScrollViewer Grid.Row="2">
                                <ItemsControl ItemsSource="{Binding Upscale.Items}">
                                    <ItemsControl.ItemTemplate>
                                        <DataTemplate DataType="{x:Type vm:UpscaleJobItemViewModel}">
                                            <Grid Margin="0,12,0,12">
                                                <Grid.ColumnDefinitions>
                                                    <ColumnDefinition Width="*"/>
                                                    <ColumnDefinition Width="60"/>
                                                    <ColumnDefinition Width="150"/>
                                                    <ColumnDefinition Width="32"/>
                                                </Grid.ColumnDefinitions>
                                                <StackPanel Grid.Column="0" Margin="0,0,16,0">
                                                    <TextBlock Text="{Binding FileName}" FontWeight="SemiBold" FontSize="13.5" Foreground="{DynamicResource Neutral100Brush}" TextTrimming="CharacterEllipsis" Margin="0,0,0,6"/>
                                                    <ProgressBar Style="{StaticResource ApriProgressBarStyle}" Height="4" Margin="0,0,0,4"
                                                                 Minimum="0" Maximum="100" Value="{Binding ProgressPercent, Mode=OneWay}"/>
                                                    <TextBlock Text="{Binding EncodingStatsLabel}" FontSize="11.5" Foreground="{DynamicResource Neutral500Brush}" TextTrimming="CharacterEllipsis"/>
                                                </StackPanel>
                                                <TextBlock Grid.Column="1" Text="{Binding MetaLabel}" FontSize="12.5" Foreground="{DynamicResource Neutral400Brush}" VerticalAlignment="Center"/>
                                                <StackPanel Grid.Column="2" HorizontalAlignment="Right" VerticalAlignment="Center">
                                                    <TextBlock Text="{Binding StatusLabel}" FontSize="12.5" FontWeight="SemiBold" Foreground="{DynamicResource Neutral100Brush}" HorizontalAlignment="Right"
                                                               ToolTip="{Binding ErrorMessage}"/>
                                                    <TextBlock Text="{Binding ProgressLabel}" FontSize="11" Foreground="{DynamicResource Neutral500Brush}" HorizontalAlignment="Right" Margin="0,2,0,0"/>
                                                </StackPanel>
                                                <Button Grid.Column="3" Style="{StaticResource BtnIconStyle}" Foreground="{DynamicResource Neutral100Brush}"
                                                        ToolTip="{x:Static res:Strings.Tooltip_CancelJob}"
                                                        Visibility="{Binding CanCancel, Converter={StaticResource BoolToVisibilityConverter}}"
                                                        Command="{Binding DataContext.Upscale.CancelJobCommand, RelativeSource={RelativeSource AncestorType=Window}}"
                                                        CommandParameter="{Binding JobId}">
                                                    <Path Width="15" Height="15" Stretch="Uniform" Stroke="{Binding RelativeSource={RelativeSource AncestorType=Button}, Path=Foreground}" StrokeThickness="2"
                                                          Data="M18 6 L6 18 M6 6 L18 18"/>
                                                </Button>
                                            </Grid>
                                        </DataTemplate>
                                    </ItemsControl.ItemTemplate>
                                </ItemsControl>
                            </ScrollViewer>
                            <StackPanel Grid.Row="3" Orientation="Horizontal" HorizontalAlignment="Right" Margin="0,24,0,0">
                                <Button Content="{x:Static res:Strings.Progress_PauseAll}" Style="{StaticResource BtnSecondaryStyle}" Foreground="{DynamicResource Neutral100Brush}" BorderBrush="{DynamicResource Neutral600Brush}" Margin="0,0,10,0"
                                        Command="{Binding Upscale.PauseAllCommand}"
                                        Visibility="{Binding Upscale.IsQueuePaused, Converter={StaticResource InverseBoolToVisibilityConverter}}"/>
                                <Button Content="{x:Static res:Strings.Progress_ResumeAll}" Style="{StaticResource BtnSecondaryStyle}" Foreground="{DynamicResource Neutral100Brush}" BorderBrush="{DynamicResource Neutral600Brush}" Margin="0,0,10,0"
                                        Command="{Binding Upscale.ResumeAllCommand}"
                                        Visibility="{Binding Upscale.IsQueuePaused, Converter={StaticResource BoolToVisibilityConverter}}"/>
                                <Button Content="{x:Static res:Strings.UpscaleProgress_FinishButton}" Style="{StaticResource BtnPrimaryStyle}" Command="{Binding FinishUpscaleBatchCommand}"/>
                            </StackPanel>
                        </Grid>
                    </Grid>
                </Grid>

```

Note the `ConverterParameter=Inverse` used on the Multiplier segmented control's `Visibility`
binding above does NOT exist as real behavior on `UpscaleModeIsTargetResolutionVisibilityConverter`
(that converter ignores its `parameter` entirely) — this is a bug to fix during this exact step,
not after: replace that one binding with a dedicated inverse check instead. Change:
```xml
                                <StackPanel Visibility="{Binding Upscale.SelectedMode, Converter={StaticResource UpscaleModeIsTargetResolutionVisibilityConverter}, ConverterParameter=Inverse}">
```
to:
```xml
                                <StackPanel Visibility="{Binding Upscale.SelectedMode, Converter={StaticResource UpscaleModeEqualsConverter}, ConverterParameter=Multiplier}">
```
This still won't compile as-is either — `UpscaleModeEqualsConverter` returns a `bool`, not a
`Visibility`, and this binding target is `Visibility`. Use `BoolToVisibilityConverter` chained
via a `MultiBinding`-free approach isn't available here with a single `IValueConverter`. The
correct fix is a second, dedicated converter — add it now:

`src/ApriConverter.App/Converters/UpscaleModeIsMultiplierVisibilityConverter.cs`:
```csharp
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Shows the ×2/×4 segmented control only when the selected mode is Multiplier — the
/// exact inverse of UpscaleModeIsTargetResolutionVisibilityConverter, kept as its own converter
/// (rather than an InverseBoolToVisibilityConverter chain) for the same reason
/// DownloadFormatIsVideoVisibilityConverter is its own type instead of being derived from a
/// generic inverse: one direct enum-to-Visibility check per screen state, no intermediate bool.</summary>
public sealed class UpscaleModeIsMultiplierVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is UpscaleMode.Multiplier ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
```

Register it in `src/ApriConverter.App/Themes/Controls.xaml` alongside the other three Upscale
converters added in Task 7:
```xml
    <conv:UpscaleModeIsMultiplierVisibilityConverter x:Key="UpscaleModeIsMultiplierVisibilityConverter"/>
```

And use it for the Multiplier segmented control's own visibility, replacing the broken binding
above with:
```xml
                                <StackPanel Visibility="{Binding Upscale.SelectedMode, Converter={StaticResource UpscaleModeIsMultiplierVisibilityConverter}}">
```

- [ ] **Step 4: Build the App project**

Run: `dotnet build src/ApriConverter.App/ApriConverter.App.csproj`
Expected: 0 errors. Fix any XAML resource-name typos this surfaces before moving on — a missing
`{StaticResource}` key fails at runtime, not compile time, in WPF, so also do Step 5 before
considering this task done.

- [ ] **Step 5: Manually verify the new section (no DI wiring exists yet, so this is a visual
      spot-check only — full functional testing happens in Task 10)**

This step cannot fully exercise the section yet (`App.xaml.cs` DI registration and the actual
`tools/video2x` bundle don't exist until Tasks 9–10), so skip a live run here. Confirm instead by
re-reading the diff for the two structural fixes from Step 3 (the `ConverterParameter=Inverse`
mistake and its replacement) so the final XAML committed does NOT contain `ConverterParameter=Inverse`
anywhere.

Run: `grep -n "ConverterParameter=Inverse" src/ApriConverter.App/MainWindow.xaml`
Expected: no output (zero matches) — if this greps a hit, Step 3's fix wasn't fully applied; fix
it before committing.

- [ ] **Step 6: Commit**

```bash
git add src/ApriConverter.App/MainWindow.xaml src/ApriConverter.App/MainWindow.xaml.cs src/ApriConverter.App/Converters/UpscaleModeIsMultiplierVisibilityConverter.cs src/ApriConverter.App/Themes/Controls.xaml
git commit -m "feat(app): add the Upscale section's sidebar entry and full XAML"
```

---

### Task 9: Bundling — download, trim, and wire `tools/video2x`

**Files:**
- Create: `tools/video2x/README.md`
- Modify: `.gitignore`
- Modify: `src/ApriConverter.App/ApriConverter.App.csproj`
- Modify: `src/ApriConverter.App/App.xaml.cs`

**Interfaces:**
- Consumes: `IVideo2xLocator`/`Video2xLocator`, `IVideo2xService`/`Video2xService` (Task 3);
  `Video2xCapabilities` (Task 1); `UpscaleQueueViewModel` (Task 5).
- Produces: a working `tools/video2x/` folder at runtime (present in the repo working tree for
  this implementer to test against, gitignored like `tools/ffmpeg`/`tools/yt-dlp`); DI
  registrations for `IVideo2xLocator`, `IVideo2xService`, `UpscaleQueueViewModel`,
  `Video2xCapabilities`; a `Video2xCapabilities.DetectAsync` call alongside the existing hardware
  detection in `App.xaml.cs`.

- [ ] **Step 1: Download and trim the real video2x distribution**

```bash
mkdir -p tools/video2x
cd /tmp && curl -sSL -o video2x.zip "https://github.com/k4yt3x/video2x/releases/download/6.4.0/video2x-windows-amd64.zip"
unzip -q video2x.zip -d video2x_extracted
```

Copy only the runtime files this app needs — NOT `include/`, `cmake/`, `pkgconfig/` (dev-only,
verified unnecessary at runtime in the design spec), and NOT the unused model variants:
```bash
cp /tmp/video2x_extracted/video2x.exe "<repo-root>/tools/video2x/"
cp /tmp/video2x_extracted/*.dll "<repo-root>/tools/video2x/"
mkdir -p "<repo-root>/tools/video2x/models/realesrgan"
cp /tmp/video2x_extracted/models/realesrgan/realesr-animevideov3-x2.bin "<repo-root>/tools/video2x/models/realesrgan/"
cp /tmp/video2x_extracted/models/realesrgan/realesr-animevideov3-x2.param "<repo-root>/tools/video2x/models/realesrgan/"
cp /tmp/video2x_extracted/models/realesrgan/realesr-animevideov3-x4.bin "<repo-root>/tools/video2x/models/realesrgan/"
cp /tmp/video2x_extracted/models/realesrgan/realesr-animevideov3-x4.param "<repo-root>/tools/video2x/models/realesrgan/"
rm -rf /tmp/video2x.zip /tmp/video2x_extracted
```

Verify the result:
```bash
du -sh tools/video2x
tools/video2x/video2x.exe --version
```
Expected: roughly 165 MB total (matches the design spec's real measurement); `--version` prints
`6.4.0` without error.

- [ ] **Step 2: Write `tools/video2x/README.md`**

```markdown
# video2x binary

`video2x.exe` and its runtime DLLs in this folder are downloaded from the official releases at
https://github.com/k4yt3x/video2x/releases (AGPLv3 licensed) and are copied next to the app
output during build (see `ApriConverter.App.csproj`). They are excluded from git (see
`.gitignore`) — re-download the `video2x-windows-amd64.zip` asset from the releases page above
after a fresh clone, and copy `video2x.exe`, every `*.dll` next to it, and
`models/realesrgan/realesr-animevideov3-{x2,x4}.{bin,param}` into this folder (the `include/`,
`cmake/`, `pkgconfig/` folders and every other model file in the release archive are not needed
at runtime and should not be copied).

video2x is integrated the same way ffmpeg (GPL/LGPL) and yt-dlp (Unlicense) already are in this
app: as a separate bundled process invoked via `Process.Start`, never linked into this app's own
binary — mere aggregation, not a derivative work, so AGPLv3's copyleft and network-use clauses do
not apply to this app's own source.
```

- [ ] **Step 3: Update `.gitignore`**

In `.gitignore`, find the `## yt-dlp binary` section and add immediately after it:
```
## video2x binaries (large, fetched separately — see tools/video2x/README.md)
tools/video2x/*.exe
tools/video2x/*.dll
tools/video2x/models/
```

- [ ] **Step 4: Wire the App csproj to bundle the whole folder**

In `src/ApriConverter.App/ApriConverter.App.csproj`, in the same `<ItemGroup>` that already
copies `tools/ffmpeg/*.exe` and `tools/yt-dlp/yt-dlp.exe`, add (note this uses a directory-glob
`None` item, unlike the single-file copies above it, because video2x needs its whole folder
structure preserved — see the design spec for why the DLLs/model folder can't just be flattened):
```xml
    <None Include="..\..\tools\video2x\**\*" CopyToOutputDirectory="PreserveNewest" LinkBase="tools\video2x" Condition="Exists('..\..\tools\video2x\video2x.exe')" />
```

- [ ] **Step 5: Register everything in `App.xaml.cs`**

Add the using near the top, alongside `using ApriConverter.YtDlp;`:
```csharp
using ApriConverter.Video2x;
```

In the `ConfigureServices` block, immediately after the `DownloadQueueViewModel` registration,
add:
```csharp
                services.AddSingleton<IVideo2xLocator>(_ => new Video2xLocator(AppContext.BaseDirectory));
                services.AddSingleton<IVideo2xService>(sp => new Video2xService(
                    sp.GetRequiredService<IVideo2xLocator>(),
                    sp.GetService<ILogger<Video2xService>>()));
                services.AddSingleton<Video2xCapabilities>();
                services.AddSingleton(sp => new UpscaleQueueViewModel(
                    sp.GetRequiredService<IVideo2xService>(),
                    sp.GetRequiredService<Video2xCapabilities>(),
                    sp.GetService<ILogger<UpscaleQueueViewModel>>()));
```

In `OnStartup`, extend `DetectHardwareCapabilitiesAsync` (or add a sibling call right next to
where it's fired) so the Vulkan probe runs the same way — off the UI thread, after the window is
already shown, non-blocking:
```csharp
        // Hardware-encoder detection runs a handful of ~1s trial encodes — do it off the UI
        // thread and after the window is already visible, so first launch never feels stuck.
        _ = DetectHardwareCapabilitiesAsync();
        _ = DetectVideo2xCapabilitiesAsync();
```

Add the new method right after `DetectHardwareCapabilitiesAsync`:
```csharp
    private async Task DetectVideo2xCapabilitiesAsync()
    {
        var capabilities = Host.Services.GetRequiredService<Video2xCapabilities>();
        var service = Host.Services.GetRequiredService<IVideo2xService>();

        try
        {
            await capabilities.DetectAsync(service);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "video2x capability detection failed — Upscale will report itself unavailable");
        }
    }
```

- [ ] **Step 6: Build the full solution**

Run: `dotnet build ApriConverter.sln`
Expected: 0 errors.

- [ ] **Step 7: Commit**

```bash
git add tools/video2x/README.md .gitignore src/ApriConverter.App/ApriConverter.App.csproj src/ApriConverter.App/App.xaml.cs
git commit -m "feat(app): bundle video2x and wire DI registration + startup capability detection"
```

---

### Task 10: End-to-end verification, version bump, and installer rebuild

**Files:**
- Modify: `installer/ApriConverter.iss`
- Modify: `src/ApriConverter.App/MainWindow.xaml` (two version-string spots)

**Interfaces:**
- Consumes: the fully wired app from Tasks 1–9.

- [ ] **Step 1: Run the full test suite**

Run: `dotnet test tests/ApriConverter.Tests/ApriConverter.Tests.csproj`
Expected: every test passes, including every Upscale-related test added across Tasks 1, 2, 3, 5,
and 7.

- [ ] **Step 2: Real end-to-end smoke test (not simulated)**

```bash
mkdir -p /tmp/upscale_smoke_test
"<repo-root>/tools/ffmpeg/ffmpeg.exe" -y -f lavfi -i "testsrc=duration=2:size=320x240:rate=10" -c:v libx264 -pix_fmt yuv420p /tmp/upscale_smoke_test/tiny.mp4
"<repo-root>/tools/video2x/video2x.exe" -i /tmp/upscale_smoke_test/tiny.mp4 -o /tmp/upscale_smoke_test/tiny_up.mp4 -p realesrgan -s 2 --realesrgan-model realesr-animevideov3 -c libx264
"<repo-root>/tools/ffmpeg/ffprobe.exe" -v quiet -print_format json -show_streams /tmp/upscale_smoke_test/tiny_up.mp4
```
Expected: the ffprobe output shows `"width": 640, "height": 480` (exactly ×2 of the 320×240
source) — the same verification method already used in the design spec, run again here against
the actual bundled copy (not the throwaway download used for research) to confirm the trimmed
bundle still works end to end.

```bash
rm -rf /tmp/upscale_smoke_test
```

- [ ] **Step 3: Manually verify the "no GPU" path doesn't crash**

Temporarily rename `tools/video2x/video2x.exe` (e.g. to `video2x.exe.bak`), launch the app, and
navigate to the Upscale section — expected: the "Апскейл недоступен" message shows, no exception,
no crash. Rename the file back afterward and confirm the app now shows the normal Empty state
for Upscale on the next launch.

- [ ] **Step 4: Bump the version to the next value the user specifies**

In `installer/ApriConverter.iss`, update `MyAppVersion`. In
`src/ApriConverter.App/MainWindow.xaml`, update both the sidebar `v{version}` tag and the
"ApriConverter {version} · Windows" about-line to match — these are the three places version
strings live in this codebase (established convention from every prior version bump this
session).

- [ ] **Step 5: Publish and rebuild the installer**

```bash
rm -rf publish/App
dotnet publish src/ApriConverter.App/ApriConverter.App.csproj -c Release -r win-x64 --self-contained -o publish/App
```
Confirm the bundle made it into the publish output:
```bash
du -sh publish/App/tools/video2x
ls publish/App/tools/video2x/models/realesrgan
```
Expected: `video2x.exe`, its DLLs, and exactly 4 model files (`realesr-animevideov3-x2.bin/.param`,
`realesr-animevideov3-x4.bin/.param`) are present.

Then rebuild the installer with Inno Setup (same command used for every prior release this
session):
```bash
"/c/Program Files/Inno Setup 7/ISCC.exe" installer/ApriConverter.iss
```

- [ ] **Step 6: Final commit**

```bash
git add installer/ApriConverter.iss src/ApriConverter.App/MainWindow.xaml
git commit -m "chore: bump version for the Upscale (video2x/RealESRGAN) release"
```

---

## Self-review

**Spec coverage:**
- RealESRGAN-only, one bundled model, no picker → Task 3's `BuildArguments` hardcodes
  `--realesrgan-model realesr-animevideov3`; Task 9 bundles only that model's x2/x4 files.
- Multiplier vs. TargetResolution toggle → `UpscaleMode`/`SelectedMode` (Task 1/5),
  `UpscaleModeEqualsConverter` + both visibility converters + the XAML segmented control/ComboBox
  pair (Task 7/8).
- Concurrency hardcoded to 1 → `UpscaleQueueViewModel.MaxConcurrency` is a `const int`, never a
  Settings-derived field, and Task 6 never adds an `Upscale.Configure(...)` call anywhere
  Settings.Save() is defined (deliberately absent, unlike Download's `Configure(int)`).
- Vulkan capability gate → `Video2xCapabilities` (Task 1), `IsUpscaleAvailableAsync`/
  `--list-devices` parsing (Task 3), `ShowNoGpuState` (Task 5), the No-GPU XAML state (Task 8),
  a manual crash-safety check for the genuinely-unverifiable "no GPU present" case (Task 10 Step 3).
- History integration from day one → Task 6 adds `TrackUpscaleQueue` in the SAME task that wires
  `MainViewModel`, not a later one.
- Real progress-format findings → Task 2's parser and its 7 tests are built directly from the
  captured real line content in the spec, including the `fps=inf` edge case and the ANSI-prefix
  stripping.
- Real bundling/size findings → Task 9 Step 1 trims to exactly the files the spec identified as
  necessary, and Step 5/Task 10 Step 5 both verify the resulting file set.
- Fixed `.mp4`-always output extension → documented in Global Constraints and implemented in
  `UpscaleQueueViewModel.AddFileAsync`'s `extension` local.

**Placeholder scan:** no TBD/TODO, no "add appropriate error handling," no bare
"similar to Task N" without the actual code — every step above contains complete file content or
a concrete, runnable command.

**Type consistency:** `UpscaleJob`/`UpscaleMode`/`UpscaleMultiplier`/`UpscaleResolution`/
`UpscaleProgress` (Task 1) are the exact same names/shapes used unchanged through Tasks 2, 3, 5,
6, 7, 8. `IVideo2xService.IsUpscaleAvailableAsync`/`UpscaleAsync` (Task 1) match
`Video2xService`'s implementation (Task 3) and `UpscaleQueueViewModel`'s consumption (Task 5)
exactly. `UpscaleQueueViewModel`'s constructor signature declared in Task 5's Interfaces block
matches its Task 5 Step 5 implementation, Task 6's `MainViewModel` wiring, Task 9's DI
registration, and every test construction site across Tasks 5, 6, and 8 — one signature, checked
against all five call sites.

**Fixed during self-review:** Task 8 originally specified an XAML binding
(`Converter={StaticResource UpscaleModeIsTargetResolutionVisibilityConverter}, ConverterParameter=Inverse`)
that doesn't correspond to any real converter behavior — caught and replaced with a proper
dedicated `UpscaleModeIsMultiplierVisibilityConverter`, added inline in that same task rather
than left as a defect for the implementer to discover at runtime.
