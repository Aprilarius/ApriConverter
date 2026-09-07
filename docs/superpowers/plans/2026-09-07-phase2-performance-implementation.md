# ApriConverter Phase 2 (Performance) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Real hardware-accelerated encoding with CPU fallback, a genuinely parallel self-advancing conversion queue, resource controls (threads/process priority/concurrency/GPU-job limit) that actually do something, a performance benchmark, target-file-size compression, and an expanded preset library.

**Architecture:** Extends the existing three-layer solution (`Core`/`FFmpeg`/`App`) from Phase 1. New pure logic (bitrate-for-target-size, concurrency heuristic, hardware-encoder selection) lands in `Core` with full unit coverage. New FFmpeg-shelling logic (encoder probing, benchmarking) lands in `ApriConverter.FFmpeg`, following the same real-binary-integration-test pattern Phase 1 established. The riskiest change is `QueueViewModel`'s move from one active job to N concurrent jobs — get that right with thorough tests before touching UI.

**Tech Stack:** .NET 8, WPF (`net8.0-windows`), CommunityToolkit.Mvvm, xUnit + FluentAssertions + Xunit.SkippableFact (already used in Phase 1 for FFmpeg-dependent tests).

**Spec:** [docs/superpowers/specs/2026-09-07-phase2-performance-design.md](../specs/2026-09-07-phase2-performance-design.md)

## Global Constraints

- `Core` must not reference `ApriConverter.FFmpeg`, WPF assemblies, or `System.Management` — same rule as Phase 1, still enforced.
- "GPU % limit" is implemented as **max simultaneous GPU-accelerated jobs** (default 1), not a true load throttle — the spec names this explicitly as a scope cut from the original brief; do not attempt real GPU-percentage throttling.
- The benchmark screen shows **numbers** (measured realtime-multiplier per encoder + a recommendation), not live CPU/GPU load graphs — also an explicit spec scope cut.
- Every new pure-logic class gets xUnit tests; every new FFmpeg-shelling class gets a `[SkippableFact]`-guarded real-binary integration test (skip cleanly, don't fail, when `tools/ffmpeg/*.exe` is absent — same pattern as Phase 1's `FFprobeServiceIntegrationTests`).
- All user-facing strings are Russian by default (existing convention — new Settings/benchmark UI text follows the same plain-Russian-string pattern already used throughout `MainWindow.xaml`, not the `.resx` system, which Phase 1 only partially wired up).
- Work happens in the existing worktree `.worktrees/phase1-mvp` (branch `phase1-mvp`) — Phase 1's redesigned app and its 59 passing tests already live there; do not create a new worktree for this plan.

---

## File Structure

```
src/ApriConverter.Core/
  Models/
    HardwareEncoderKind.cs        (Task 1) — enum + HardwareEncoderNames mapping
    EncodingSettings.cs           (Task 1) — + HardwareAccel/MaxThreads/ProcessPriority
    HardwareInfo.cs               (Task 1) — + LogicalProcessorCount
    AppSettings.cs                (Task 1) — + PreferredHardwareAccel/MaxCpuThreads/ProcessPriority/MaxSimultaneousGpuJobs
    BenchmarkResult.cs            (Task 1) — BenchmarkResult + BenchmarkReport records
  Abstractions/
    IHardwareEncoderProbe.cs      (Task 1)
    IHardwareBenchmarkService.cs  (Task 1)
  HardwareCapabilities.cs         (Task 1)
  SizeEstimator.cs                (Task 2) — + CalculateBitrateForTargetSize
  BenchmarkRecommendation.cs      (Task 3)
  HardwareAccelSelector.cs        (Task 4)
  BuiltInPresets.cs               (Task 9) — + 7 device/social presets

src/ApriConverter.FFmpeg/
  FFmpegArgumentBuilder.cs        (Task 5) — hardware encoder + -threads mapping
  FFmpegProcessRunner.cs          (Task 6) — sets Process.PriorityClass
  FFmpegHardwareEncoderProbe.cs   (Task 7)
  FFmpegHardwareBenchmarkService.cs (Task 8)

src/ApriConverter.App/
  Services/WmiHardwareInfoProvider.cs   (Task 1) — + LogicalProcessorCount
  ViewModels/QueueViewModel.cs          (Task 10) — parallel scheduling rewrite
  ViewModels/OutputSettingsViewModel.cs (Task 11) — target-size mode + hardware accel
  ViewModels/SettingsViewModel.cs       (Task 12) — new performance/resource fields
  ViewModels/BenchmarkViewModel.cs      (Task 14)
  App.xaml.cs                            (Task 13) — DI registrations + startup detection
  MainWindow.xaml                        (Task 14, Task 15) — Settings rows, benchmark panel, dialog target-size UI, command-binding fixes

tests/ApriConverter.Tests/
  HardwareInfoViewModelTests.cs, MainViewModelTests.cs, WmiHardwareInfoProviderTests.cs, JsonSettingsStoreTests.cs  (Task 1, updated)
  SizeEstimatorTests.cs                       (Task 2, extended)
  BenchmarkRecommendationTests.cs             (Task 3)
  HardwareAccelSelectorTests.cs               (Task 4)
  FFmpegArgumentBuilderTests.cs                (Task 5, extended)
  FFmpegProcessRunnerTests.cs                  (Task 6, extended)
  FFmpegHardwareEncoderProbeTests.cs           (Task 7)
  FFmpegHardwareBenchmarkServiceTests.cs       (Task 8)
  BuiltInPresetsTests.cs                        (Task 9, extended)
  QueueViewModelTests.cs                        (Task 10, extended heavily)
  OutputSettingsViewModelTests.cs               (Task 11, extended)
  SettingsViewModelTests.cs                     (Task 12)
```

---

### Task 1: Core models and abstractions for hardware acceleration and benchmarking

**Files:**
- Create: `src/ApriConverter.Core/Models/HardwareEncoderKind.cs`
- Create: `src/ApriConverter.Core/Models/BenchmarkResult.cs`
- Create: `src/ApriConverter.Core/Abstractions/IHardwareEncoderProbe.cs`
- Create: `src/ApriConverter.Core/Abstractions/IHardwareBenchmarkService.cs`
- Create: `src/ApriConverter.Core/HardwareCapabilities.cs`
- Modify: `src/ApriConverter.Core/Models/EncodingSettings.cs`
- Modify: `src/ApriConverter.Core/Models/HardwareInfo.cs`
- Modify: `src/ApriConverter.Core/Models/AppSettings.cs`
- Modify: `src/ApriConverter.App/Services/WmiHardwareInfoProvider.cs`
- Modify: `tests/ApriConverter.Tests/HardwareInfoViewModelTests.cs`
- Modify: `tests/ApriConverter.Tests/MainViewModelTests.cs`
- Modify: `tests/ApriConverter.Tests/WmiHardwareInfoProviderTests.cs`
- Modify: `tests/ApriConverter.Tests/JsonSettingsStoreTests.cs`

**Interfaces:**
- Produces: `HardwareEncoderKind` enum (`NvencH264, NvencHevc, QsvH264, QsvHevc, AmfH264, AmfHevc`), `HardwareEncoderNames.For(HardwareEncoderKind) -> string` and `HardwareEncoderNames.All -> IReadOnlyList<HardwareEncoderKind>`, `EncodingSettings.HardwareAccel/MaxThreads/ProcessPriority`, `HardwareInfo` with a 4th `LogicalProcessorCount` field, `AppSettings.PreferredHardwareAccel/MaxCpuThreads/ProcessPriority/MaxSimultaneousGpuJobs`, `BenchmarkResult(string EncoderLabel, double RealtimeMultiplier)`, `BenchmarkReport(IReadOnlyList<BenchmarkResult> Results, int RecommendedConcurrency)`, `IHardwareEncoderProbe.DetectAvailableEncodersAsync`, `IHardwareBenchmarkService.RunAsync`, `HardwareCapabilities` (mutable state holder with `AvailableEncoders` + `DetectAsync`) — every later task in this plan depends on these exact names.

- [ ] **Step 1: Write the new/changed model and abstraction files**

`src/ApriConverter.Core/Models/HardwareEncoderKind.cs`:
```csharp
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
```

`src/ApriConverter.Core/Models/BenchmarkResult.cs`:
```csharp
namespace ApriConverter.Core.Models;

public sealed record BenchmarkResult(string EncoderLabel, double RealtimeMultiplier);

public sealed record BenchmarkReport(IReadOnlyList<BenchmarkResult> Results, int RecommendedConcurrency);
```

`src/ApriConverter.Core/Abstractions/IHardwareEncoderProbe.cs`:
```csharp
using ApriConverter.Core.Models;

namespace ApriConverter.Core.Abstractions;

public interface IHardwareEncoderProbe
{
    Task<IReadOnlyList<HardwareEncoderKind>> DetectAvailableEncodersAsync(CancellationToken cancellationToken = default);
}
```

`src/ApriConverter.Core/Abstractions/IHardwareBenchmarkService.cs`:
```csharp
using ApriConverter.Core.Models;

namespace ApriConverter.Core.Abstractions;

public interface IHardwareBenchmarkService
{
    Task<BenchmarkReport> RunAsync(IProgress<string> statusProgress, CancellationToken cancellationToken = default);
}
```

`src/ApriConverter.Core/HardwareCapabilities.cs`:
```csharp
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;

namespace ApriConverter.Core;

/// <summary>Session-lifetime cache of which hardware encoders actually work on this machine.
/// Populated once (async, non-blocking) shortly after app startup — see App.xaml.cs.</summary>
public sealed class HardwareCapabilities
{
    public IReadOnlyList<HardwareEncoderKind> AvailableEncoders { get; private set; } = Array.Empty<HardwareEncoderKind>();

    public event EventHandler? Detected;

    public async Task DetectAsync(IHardwareEncoderProbe probe, CancellationToken cancellationToken = default)
    {
        AvailableEncoders = await probe.DetectAvailableEncodersAsync(cancellationToken);
        Detected?.Invoke(this, EventArgs.Empty);
    }
}
```

Modify `src/ApriConverter.Core/Models/EncodingSettings.cs` — add three properties to the existing `EncodingSettings` record (keep everything else unchanged):
```csharp
    public HardwareEncoderKind? HardwareAccel { get; init; }
    public int? MaxThreads { get; init; }
    public System.Diagnostics.ProcessPriorityClass ProcessPriority { get; init; } = System.Diagnostics.ProcessPriorityClass.Normal;
```
(Add these as the last three members inside the `EncodingSettings` record body, after `Fps`.)

Modify `src/ApriConverter.Core/Models/HardwareInfo.cs` — change the record to add a 4th positional parameter:
```csharp
namespace ApriConverter.Core.Models;

public sealed record HardwareInfo(string CpuName, IReadOnlyList<string> GpuNames, long TotalRamBytes, int LogicalProcessorCount);
```

Modify `src/ApriConverter.Core/Models/AppSettings.cs` — add four properties inside the existing `AppSettings` class, after `NotifyWhenBatchFinishes`:
```csharp
    public string PreferredHardwareAccel { get; set; } = "Auto"; // "Auto" | "None" | "Nvenc" | "QuickSync" | "Amf"
    public int? MaxCpuThreads { get; set; } // null = don't limit, let ffmpeg choose
    public string ProcessPriority { get; set; } = "Normal"; // "Idle" | "BelowNormal" | "Normal" | "AboveNormal" | "High"
    public int MaxSimultaneousGpuJobs { get; set; } = 1;
```

Modify `src/ApriConverter.App/Services/WmiHardwareInfoProvider.cs` — change the return statement in `GetHardwareInfo()`:
```csharp
        return new HardwareInfo(cpuName, gpuNames, totalRamBytes, Environment.ProcessorCount);
```
(No WMI query needed for this — `Environment.ProcessorCount` is a plain BCL API. Add `using System;` if not already present via implicit usings — this project already has implicit usings enabled, so no import needed.)

- [ ] **Step 2: Fix the three test files that construct `HardwareInfo` with the old 3-argument shape**

In `tests/ApriConverter.Tests/HardwareInfoViewModelTests.cs`, change line 11 from:
```csharp
    public HardwareInfo GetHardwareInfo() => new("Intel Core i7-12700K", new[] { "NVIDIA GeForce RTX 3070" }, 17_179_869_184);
```
to:
```csharp
    public HardwareInfo GetHardwareInfo() => new("Intel Core i7-12700K", new[] { "NVIDIA GeForce RTX 3070" }, 17_179_869_184, 20);
```

In `tests/ApriConverter.Tests/MainViewModelTests.cs`, change line 85 from:
```csharp
    public HardwareInfo GetHardwareInfo() => new("Test CPU", Array.Empty<string>(), 8_589_934_592);
```
to:
```csharp
    public HardwareInfo GetHardwareInfo() => new("Test CPU", Array.Empty<string>(), 8_589_934_592, 8);
```

In `tests/ApriConverter.Tests/WmiHardwareInfoProviderTests.cs`, add an assertion after the existing `info.TotalRamBytes.Should().BeGreaterThan(0);` line:
```csharp
        info.LogicalProcessorCount.Should().BeGreaterThan(0);
```

In `tests/ApriConverter.Tests/JsonSettingsStoreTests.cs`, update `SaveThenLoad_RoundTripsAllFields`: change `Theme = "Black"` to `Theme = "Dark"` (the "Black" theme no longer exists after the Modernist redesign — this test's value should reflect a theme that's actually real) and add the four new fields to the `original` object so the round-trip actually exercises them:
```csharp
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
```

- [ ] **Step 2: Build and run the full suite to confirm everything still compiles and passes**

Run: `dotnet build` then `dotnet test`
Expected: 0 build errors, 59/59 (or more, if the WMI test count already grew) existing tests still pass — this task only adds fields with defaults and fixes call sites, no new test assertions beyond the two lines above, so no new failures should appear.

- [ ] **Step 3: Commit**

```bash
git add src/ApriConverter.Core/Models/HardwareEncoderKind.cs src/ApriConverter.Core/Models/BenchmarkResult.cs src/ApriConverter.Core/Abstractions/IHardwareEncoderProbe.cs src/ApriConverter.Core/Abstractions/IHardwareBenchmarkService.cs src/ApriConverter.Core/HardwareCapabilities.cs src/ApriConverter.Core/Models/EncodingSettings.cs src/ApriConverter.Core/Models/HardwareInfo.cs src/ApriConverter.Core/Models/AppSettings.cs src/ApriConverter.App/Services/WmiHardwareInfoProvider.cs tests/ApriConverter.Tests/HardwareInfoViewModelTests.cs tests/ApriConverter.Tests/MainViewModelTests.cs tests/ApriConverter.Tests/WmiHardwareInfoProviderTests.cs tests/ApriConverter.Tests/JsonSettingsStoreTests.cs
git commit -m "feat(core): add hardware-acceleration and benchmark models/abstractions"
```

---

### Task 2: SizeEstimator.CalculateBitrateForTargetSize

**Files:**
- Modify: `src/ApriConverter.Core/SizeEstimator.cs`
- Modify: `tests/ApriConverter.Tests/SizeEstimatorTests.cs`

**Interfaces:**
- Consumes: nothing new.
- Produces: `SizeEstimator.CalculateBitrateForTargetSize(TimeSpan duration, long targetSizeBytes, int audioBitrateKbps) -> int` — consumed by `OutputSettingsViewModel` (Task 11).

- [ ] **Step 1: Write the failing tests**

Add to `tests/ApriConverter.Tests/SizeEstimatorTests.cs` (inside the existing `SizeEstimatorTests` class):
```csharp
    [Fact]
    public void CalculateBitrateForTargetSize_TypicalCase_ReturnsExpectedBitrate()
    {
        // 25 MB target, 60s duration, 128 kbps audio.
        // totalKbpsBudget = 25*1024*1024*8/1000/60/1.02 = 27,258.5 kbps (approx)
        // videoBitrate = 27258 - 128 = 27130 (rounded)
        var result = SizeEstimator.CalculateBitrateForTargetSize(TimeSpan.FromSeconds(60), 25L * 1024 * 1024, 128);

        result.Should().BeCloseTo(27130, 5);
    }

    [Fact]
    public void CalculateBitrateForTargetSize_RoundTripsWithEstimateBytes_ApproximatelyMatchesTarget()
    {
        var duration = TimeSpan.FromMinutes(2);
        const long targetSizeBytes = 50L * 1024 * 1024;
        const int audioBitrateKbps = 128;

        var videoBitrateKbps = SizeEstimator.CalculateBitrateForTargetSize(duration, targetSizeBytes, audioBitrateKbps);
        var estimatedBytes = SizeEstimator.EstimateBytes(duration, videoBitrateKbps, audioBitrateKbps);

        estimatedBytes.Should().BeCloseTo(targetSizeBytes, (ulong)(targetSizeBytes / 100)); // within 1%
    }

    [Fact]
    public void CalculateBitrateForTargetSize_VeryLowTargetSize_ClampsToMinimumBitrate()
    {
        var result = SizeEstimator.CalculateBitrateForTargetSize(TimeSpan.FromMinutes(10), 1024, 128);

        result.Should().Be(100);
    }

    [Fact]
    public void CalculateBitrateForTargetSize_ZeroDuration_Throws()
    {
        var act = () => SizeEstimator.CalculateBitrateForTargetSize(TimeSpan.Zero, 25L * 1024 * 1024, 128);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }
```
Add `using FluentAssertions;` for `BeCloseTo` on `long`/`int` if not already present (it already is, per the existing file's other tests).

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter SizeEstimatorTests`
Expected: FAIL — `CalculateBitrateForTargetSize` does not exist.

- [ ] **Step 3: Write the implementation**

Add to `src/ApriConverter.Core/SizeEstimator.cs` (inside the existing `SizeEstimator` static class, alongside `EstimateBytes`):
```csharp
    public static int CalculateBitrateForTargetSize(TimeSpan duration, long targetSizeBytes, int audioBitrateKbps)
    {
        if (duration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration));
        if (targetSizeBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(targetSizeBytes));
        if (audioBitrateKbps < 0)
            throw new ArgumentOutOfRangeException(nameof(audioBitrateKbps));

        var totalKbpsBudget = targetSizeBytes * 8.0 / 1000.0 / duration.TotalSeconds / (1 + ContainerOverheadFactor);
        var videoBitrateKbps = (int)Math.Round(totalKbpsBudget - audioBitrateKbps);
        return Math.Max(100, videoBitrateKbps);
    }
```
(`ContainerOverheadFactor` is the existing private `const double ContainerOverheadFactor = 0.02;` already declared in this class for `EstimateBytes` — reuse it, don't redeclare.)

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter SizeEstimatorTests`
Expected: PASS (8 tests total: the 4 original + 4 new).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.Core/SizeEstimator.cs tests/ApriConverter.Tests/SizeEstimatorTests.cs
git commit -m "feat(core): add SizeEstimator.CalculateBitrateForTargetSize"
```

---

### Task 3: BenchmarkRecommendation

**Files:**
- Create: `src/ApriConverter.Core/BenchmarkRecommendation.cs`
- Test: `tests/ApriConverter.Tests/BenchmarkRecommendationTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `BenchmarkRecommendation.RecommendedConcurrency(int logicalProcessorCount, bool hardwareAccelAvailable) -> int` — consumed by `FFmpegHardwareBenchmarkService` (Task 8).

- [ ] **Step 1: Write the failing tests**

`tests/ApriConverter.Tests/BenchmarkRecommendationTests.cs`:
```csharp
using ApriConverter.Core;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class BenchmarkRecommendationTests
{
    [Theory]
    [InlineData(4, false, 1)]   // 4/4 = 1
    [InlineData(8, false, 2)]   // 8/4 = 2
    [InlineData(16, false, 4)]  // 16/4 = 4
    [InlineData(2, false, 1)]   // max(1, 0) = 1
    public void RecommendedConcurrency_CpuOnly_DividesByFour(int logicalProcessorCount, bool hardwareAvailable, int expected)
    {
        BenchmarkRecommendation.RecommendedConcurrency(logicalProcessorCount, hardwareAvailable).Should().Be(expected);
    }

    [Theory]
    [InlineData(4, true, 2)]    // 4/2 = 2
    [InlineData(2, true, 1)]    // max(1, 1) = 1
    [InlineData(16, true, 3)]   // min(3, 8) = 3, capped
    public void RecommendedConcurrency_HardwareAvailable_DividesByTwoUpToThree(int logicalProcessorCount, bool hardwareAvailable, int expected)
    {
        BenchmarkRecommendation.RecommendedConcurrency(logicalProcessorCount, hardwareAvailable).Should().Be(expected);
    }

    [Fact]
    public void RecommendedConcurrency_ZeroProcessors_Throws()
    {
        var act = () => BenchmarkRecommendation.RecommendedConcurrency(0, false);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter BenchmarkRecommendationTests`
Expected: FAIL — `BenchmarkRecommendation` does not exist.

- [ ] **Step 3: Write the implementation**

`src/ApriConverter.Core/BenchmarkRecommendation.cs`:
```csharp
namespace ApriConverter.Core;

/// <summary>Recommends how many files to convert simultaneously, given the machine's core
/// count and whether a working hardware encoder was found. GPU encoding barely touches the
/// CPU, so the hardware-available case allows more concurrent jobs per core than pure-CPU
/// (libx264) encoding, which saturates cores quickly.</summary>
public static class BenchmarkRecommendation
{
    public static int RecommendedConcurrency(int logicalProcessorCount, bool hardwareAccelAvailable)
    {
        if (logicalProcessorCount < 1)
            throw new ArgumentOutOfRangeException(nameof(logicalProcessorCount));

        return hardwareAccelAvailable
            ? Math.Min(3, Math.Max(1, logicalProcessorCount / 2))
            : Math.Max(1, logicalProcessorCount / 4);
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter BenchmarkRecommendationTests`
Expected: PASS (7 tests).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.Core/BenchmarkRecommendation.cs tests/ApriConverter.Tests/BenchmarkRecommendationTests.cs
git commit -m "feat(core): add BenchmarkRecommendation concurrency heuristic"
```

---

### Task 4: HardwareAccelSelector

**Files:**
- Create: `src/ApriConverter.Core/HardwareAccelSelector.cs`
- Test: `tests/ApriConverter.Tests/HardwareAccelSelectorTests.cs`

**Interfaces:**
- Consumes: `HardwareEncoderKind`, `VideoCodec` (Task 1/Phase 1).
- Produces: `HardwareAccelSelector.Select(VideoCodec codec, bool gpuAccelerationEnabled, string preferredHardwareAccel, IReadOnlyList<HardwareEncoderKind> availableEncoders) -> HardwareEncoderKind?` — consumed by `OutputSettingsViewModel` (Task 11).

- [ ] **Step 1: Write the failing tests**

`tests/ApriConverter.Tests/HardwareAccelSelectorTests.cs`:
```csharp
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
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter HardwareAccelSelectorTests`
Expected: FAIL — `HardwareAccelSelector` does not exist.

- [ ] **Step 3: Write the implementation**

`src/ApriConverter.Core/HardwareAccelSelector.cs`:
```csharp
using ApriConverter.Core.Models;

namespace ApriConverter.Core;

/// <summary>Decides which (if any) hardware encoder to use for a job, given the user's
/// preference and what actually probed as working on this machine (HardwareCapabilities).</summary>
public static class HardwareAccelSelector
{
    public static HardwareEncoderKind? Select(
        VideoCodec codec,
        bool gpuAccelerationEnabled,
        string preferredHardwareAccel,
        IReadOnlyList<HardwareEncoderKind> availableEncoders)
    {
        if (!gpuAccelerationEnabled || preferredHardwareAccel == "None")
            return null;
        if (codec != VideoCodec.H264 && codec != VideoCodec.H265)
            return null;

        var candidates = codec == VideoCodec.H264
            ? new[] { HardwareEncoderKind.NvencH264, HardwareEncoderKind.QsvH264, HardwareEncoderKind.AmfH264 }
            : new[] { HardwareEncoderKind.NvencHevc, HardwareEncoderKind.QsvHevc, HardwareEncoderKind.AmfHevc };

        if (preferredHardwareAccel != "Auto")
        {
            var vendorPrefix = preferredHardwareAccel switch
            {
                "Nvenc" => "Nvenc",
                "QuickSync" => "Qsv",
                "Amf" => "Amf",
                _ => null
            };
            if (vendorPrefix is null) return null;

            foreach (var candidate in candidates)
            {
                if (candidate.ToString().StartsWith(vendorPrefix, StringComparison.Ordinal) && availableEncoders.Contains(candidate))
                    return candidate;
            }
            // User explicitly asked for a vendor that isn't available — don't silently
            // substitute a different one; fall back to software encoding instead.
            return null;
        }

        foreach (var candidate in candidates)
        {
            if (availableEncoders.Contains(candidate))
                return candidate;
        }
        return null;
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter HardwareAccelSelectorTests`
Expected: PASS (9 tests).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.Core/HardwareAccelSelector.cs tests/ApriConverter.Tests/HardwareAccelSelectorTests.cs
git commit -m "feat(core): add HardwareAccelSelector"
```

---

### Task 5: FFmpegArgumentBuilder — hardware encoder and thread-limit mapping

**Files:**
- Modify: `src/ApriConverter.FFmpeg/FFmpegArgumentBuilder.cs`
- Modify: `tests/ApriConverter.Tests/FFmpegArgumentBuilderTests.cs`

**Interfaces:**
- Consumes: `EncodingSettings.HardwareAccel/MaxThreads` (Task 1), `HardwareEncoderNames.For` (Task 1).
- Produces: unchanged signature `FFmpegArgumentBuilder.Build(string, EncodingSettings, string) -> IReadOnlyList<string>`, now honoring the two new fields — consumed by `FFmpegProcessRunner` (already does, Phase 1).

- [ ] **Step 1: Write the failing tests**

Add to `tests/ApriConverter.Tests/FFmpegArgumentBuilderTests.cs` (inside the existing class):
```csharp
    [Fact]
    public void Build_HardwareAccelSet_UsesHardwareEncoderNameInsteadOfSoftwareCodec()
    {
        var encoding = new EncodingSettings
        {
            Container = ContainerFormat.Mp4,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Aac,
            VideoBitrateKbps = 6000,
            AudioBitrateKbps = 128,
            HardwareAccel = HardwareEncoderKind.NvencH264
        };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4");

        args.Should().Contain("-c:v").And.Contain("h264_nvenc");
        args.Should().NotContain("libx264");
    }

    [Fact]
    public void Build_NoHardwareAccel_UsesSoftwareCodecAsBefore()
    {
        var encoding = new EncodingSettings
        {
            Container = ContainerFormat.Mp4,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Aac,
            VideoBitrateKbps = 6000,
            AudioBitrateKbps = 128
        };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4");

        args.Should().Contain("-c:v").And.Contain("libx264");
    }

    [Fact]
    public void Build_MaxThreadsSet_AddsThreadsFlag()
    {
        var encoding = new EncodingSettings
        {
            Container = ContainerFormat.Mp4,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Aac,
            VideoBitrateKbps = 6000,
            AudioBitrateKbps = 128,
            MaxThreads = 4
        };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4");

        args.Should().ContainInOrder("-threads", "4");
    }

    [Fact]
    public void Build_MaxThreadsNull_OmitsThreadsFlag()
    {
        var encoding = new EncodingSettings
        {
            Container = ContainerFormat.Mp4,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Aac,
            VideoBitrateKbps = 6000,
            AudioBitrateKbps = 128
        };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4");

        args.Should().NotContain("-threads");
    }
```
Add `using ApriConverter.Core.Models;` to the test file's usings if `HardwareEncoderKind` isn't already in scope (it lives in the same `ApriConverter.Core.Models` namespace already imported for `EncodingSettings`/`VideoCodec`, so no new using should be needed).

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegArgumentBuilderTests`
Expected: FAIL — hardware/threads tests fail (feature not implemented); the 2 pre-existing tests referencing plain codecs should still pass unchanged.

- [ ] **Step 3: Modify the implementation**

In `src/ApriConverter.FFmpeg/FFmpegArgumentBuilder.cs`, replace:
```csharp
        args.Add("-c:v");
        args.Add(MapVideoCodec(encoding.VideoCodec));
```
with:
```csharp
        args.Add("-c:v");
        args.Add(encoding.HardwareAccel is HardwareEncoderKind hw ? HardwareEncoderNames.For(hw) : MapVideoCodec(encoding.VideoCodec));
```

Then, right after the existing `if (encoding.Fps is double fps) { ... }` block and before `args.Add("-c:a");`, insert:
```csharp
        if (encoding.MaxThreads is int maxThreads)
        {
            args.Add("-threads");
            args.Add(maxThreads.ToString(CultureInfo.InvariantCulture));
        }
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegArgumentBuilderTests`
Expected: PASS (7 tests: 3 original + 4 new).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.FFmpeg/FFmpegArgumentBuilder.cs tests/ApriConverter.Tests/FFmpegArgumentBuilderTests.cs
git commit -m "feat(ffmpeg): map hardware encoders and thread limit in FFmpegArgumentBuilder"
```

---

### Task 6: FFmpegProcessRunner — set process priority

**Files:**
- Modify: `src/ApriConverter.FFmpeg/FFmpegProcessRunner.cs`
- Modify: `tests/ApriConverter.Tests/FFmpegProcessRunnerTests.cs`

**Interfaces:**
- Consumes: `EncodingSettings.ProcessPriority` (Task 1).
- Produces: unchanged `FFmpegProcessRunner.RunAsync` signature, now applying the process priority — no new consumers.

- [ ] **Step 1: Modify the implementation**

In `src/ApriConverter.FFmpeg/FFmpegProcessRunner.cs`, right after `process.Start();` and before `await using var registration = ...`, insert:
```csharp
        try
        {
            process.PriorityClass = job.Encoding.ProcessPriority;
        }
        catch (InvalidOperationException)
        {
            // Process may have already exited (e.g. immediate crash) — not fatal, the
            // exit-code check below will still catch and report the real failure.
        }
```

- [ ] **Step 2: Write a real integration test that the priority is actually applied**

Add to `tests/ApriConverter.Tests/FFmpegProcessRunnerTests.cs` (inside the existing `[SkippableFact]`-using test class — follow the exact pattern of the existing `RunAsync_ConvertsGeneratedClip_ProducesOutputAndReportsProgress` test for skip-guarding and clip setup):
```csharp
    [SkippableFact]
    public async Task RunAsync_SetsConfiguredProcessPriority()
    {
        Skip.If(!_ffmpegAvailable, "tools/ffmpeg binaries not present — see tools/ffmpeg/README.md");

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
                AudioBitrateKbps = 0,
                ProcessPriority = ProcessPriorityClass.BelowNormal
            },
            OutputFilePath = _outputPath
        };

        // We can't directly observe the child process's priority after RunAsync returns
        // (it has exited by then), so this test's real assertion is indirect: it must not
        // throw, and the output file must still be produced correctly with a non-default
        // priority set. A more direct check would require hooking Process.Start, which
        // FFmpegProcessRunner doesn't expose — acceptable given the low risk of this
        // one-line change (PriorityClass is a well-understood BCL property).
        await runner.RunAsync(job, new Progress<ConversionProgress>(), CancellationToken.None);

        File.Exists(_outputPath).Should().BeTrue();
    }
```
(This test reuses `_repoRoot`, `_sampleVideoPath`, `_outputPath`, `_settingsFile`, and `_ffmpegAvailable` — all already set up by the test class's constructor/fields from Phase 1's `FFmpegProcessRunnerTests`, per the existing file. Add `using System.Diagnostics;` to the test file if `ProcessPriorityClass` isn't already resolvable — check the existing usings first; `System.Diagnostics` is likely already imported since the file already uses `System.Diagnostics.ProcessStartInfo` in its helper method.)

- [ ] **Step 3: Run the test to verify it passes**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegProcessRunnerTests`
Expected: PASS (3 tests: 2 original + 1 new), or all 3 SKIPPED if `tools/ffmpeg` binaries are absent on this machine.

- [ ] **Step 4: Commit**

```bash
git add src/ApriConverter.FFmpeg/FFmpegProcessRunner.cs tests/ApriConverter.Tests/FFmpegProcessRunnerTests.cs
git commit -m "feat(ffmpeg): apply configured process priority to the ffmpeg child process"
```

---

### Task 7: FFmpegHardwareEncoderProbe

**Files:**
- Create: `src/ApriConverter.FFmpeg/FFmpegHardwareEncoderProbe.cs`
- Test: `tests/ApriConverter.Tests/FFmpegHardwareEncoderProbeTests.cs`

**Interfaces:**
- Consumes: `IFFmpegLocator` (Phase 1), `HardwareEncoderKind`/`HardwareEncoderNames` (Task 1).
- Produces: `FFmpegHardwareEncoderProbe : IHardwareEncoderProbe` — consumed by `App.xaml.cs` DI (Task 13) and `FFmpegHardwareBenchmarkService` (Task 8).

- [ ] **Step 1: Write the implementation**

`src/ApriConverter.FFmpeg/FFmpegHardwareEncoderProbe.cs`:
```csharp
using System.Diagnostics;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;

namespace ApriConverter.FFmpeg;

public sealed class FFmpegHardwareEncoderProbe : IHardwareEncoderProbe
{
    private readonly IFFmpegLocator _locator;

    public FFmpegHardwareEncoderProbe(IFFmpegLocator locator)
    {
        _locator = locator;
    }

    public async Task<IReadOnlyList<HardwareEncoderKind>> DetectAvailableEncodersAsync(CancellationToken cancellationToken = default)
    {
        var paths = _locator.Locate();
        if (paths is null) return Array.Empty<HardwareEncoderKind>();

        var available = new List<HardwareEncoderKind>();
        foreach (var kind in HardwareEncoderNames.All)
        {
            if (await TryEncoderAsync(paths.FFmpegExePath, HardwareEncoderNames.For(kind), cancellationToken))
                available.Add(kind);
        }
        return available;
    }

    private static async Task<bool> TryEncoderAsync(string ffmpegExePath, string encoderName, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo(ffmpegExePath)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in new[] { "-f", "lavfi", "-i", "testsrc=duration=1:size=320x240:rate=25", "-c:v", encoderName, "-f", "null", "-" })
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi);
        if (process is null) return false;

        // Drain both streams concurrently — a one-second test encode can still emit enough
        // stderr chatter to fill the pipe buffer and deadlock WaitForExitAsync otherwise
        // (the exact footgun documented in Phase 1's FFprobeServiceIntegrationTests).
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await Task.WhenAll(stdoutTask, stderrTask);
        await process.WaitForExitAsync(cancellationToken);

        return process.ExitCode == 0;
    }
}
```

- [ ] **Step 2: Write and run a real integration test**

`tests/ApriConverter.Tests/FFmpegHardwareEncoderProbeTests.cs`:
```csharp
using ApriConverter.Core;
using ApriConverter.FFmpeg;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFmpegHardwareEncoderProbeTests : IDisposable
{
    private readonly string _repoRoot;
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"apriconverter-hwprobe-{Guid.NewGuid()}.json");
    private readonly bool _ffmpegAvailable;

    public FFmpegHardwareEncoderProbeTests()
    {
        _repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        _ffmpegAvailable = File.Exists(Path.Combine(_repoRoot, "tools", "ffmpeg", "ffmpeg.exe"));
    }

    [SkippableFact]
    public async Task DetectAvailableEncodersAsync_RealFFmpeg_ReturnsAListWithoutThrowing()
    {
        Skip.If(!_ffmpegAvailable, "tools/ffmpeg binaries not present — see tools/ffmpeg/README.md");

        var locator = new FFmpegLocator(_repoRoot, new JsonSettingsStore(_settingsFile));
        var probe = new FFmpegHardwareEncoderProbe(locator);

        var result = await probe.DetectAvailableEncodersAsync();

        // Can't assert which encoders are present — depends on this machine's actual GPU/drivers.
        // Only asserts the probe completes cleanly and returns a real (possibly empty) list.
        result.Should().NotBeNull();
    }

    [Fact]
    public async Task DetectAvailableEncodersAsync_FFmpegNotFound_ReturnsEmptyListInsteadOfThrowing()
    {
        var missingDir = Path.Combine(Path.GetTempPath(), $"apriconverter-missing-{Guid.NewGuid()}");
        var locator = new FFmpegLocator(missingDir, new JsonSettingsStore(_settingsFile));
        var probe = new FFmpegHardwareEncoderProbe(locator);

        var result = await probe.DetectAvailableEncodersAsync();

        result.Should().BeEmpty();
    }

    public void Dispose()
    {
        if (File.Exists(_settingsFile)) File.Delete(_settingsFile);
    }
}
```

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegHardwareEncoderProbeTests`
Expected: PASS (2 tests; the first SKIPPED if binaries absent, the second always runs since it doesn't need real binaries).

- [ ] **Step 3: Commit**

```bash
git add src/ApriConverter.FFmpeg/FFmpegHardwareEncoderProbe.cs tests/ApriConverter.Tests/FFmpegHardwareEncoderProbeTests.cs
git commit -m "feat(ffmpeg): add FFmpegHardwareEncoderProbe"
```

---

### Task 8: FFmpegHardwareBenchmarkService

**Files:**
- Create: `src/ApriConverter.FFmpeg/FFmpegHardwareBenchmarkService.cs`
- Test: `tests/ApriConverter.Tests/FFmpegHardwareBenchmarkServiceTests.cs`

**Interfaces:**
- Consumes: `IFFmpegLocator` (Phase 1), `IHardwareEncoderProbe` (Task 1/7), `IHardwareInfoProvider`/`HardwareInfo.LogicalProcessorCount` (Task 1), `BenchmarkRecommendation.RecommendedConcurrency` (Task 3), `HardwareEncoderNames` (Task 1).
- Produces: `FFmpegHardwareBenchmarkService : IHardwareBenchmarkService` — consumed by `App.xaml.cs` DI (Task 13) and `BenchmarkViewModel` (Task 14).

- [ ] **Step 1: Write the implementation**

`src/ApriConverter.FFmpeg/FFmpegHardwareBenchmarkService.cs`:
```csharp
using System.Diagnostics;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;

namespace ApriConverter.FFmpeg;

public sealed class FFmpegHardwareBenchmarkService : IHardwareBenchmarkService
{
    private const double ClipDurationSeconds = 3.0;

    private readonly IFFmpegLocator _locator;
    private readonly IHardwareEncoderProbe _encoderProbe;
    private readonly IHardwareInfoProvider _hardwareInfoProvider;

    public FFmpegHardwareBenchmarkService(IFFmpegLocator locator, IHardwareEncoderProbe encoderProbe, IHardwareInfoProvider hardwareInfoProvider)
    {
        _locator = locator;
        _encoderProbe = encoderProbe;
        _hardwareInfoProvider = hardwareInfoProvider;
    }

    public async Task<BenchmarkReport> RunAsync(IProgress<string> statusProgress, CancellationToken cancellationToken = default)
    {
        var paths = _locator.Locate() ?? throw new FFmpegNotFoundException();
        var results = new List<BenchmarkResult>();

        statusProgress.Report("Тестируем CPU (libx264)…");
        var softwareSpeed = await MeasureEncoderSpeedAsync(paths.FFmpegExePath, "libx264", cancellationToken);
        if (softwareSpeed is double swSpeed)
            results.Add(new BenchmarkResult("CPU (libx264)", swSpeed));

        var availableHardware = await _encoderProbe.DetectAvailableEncodersAsync(cancellationToken);
        foreach (var kind in availableHardware)
        {
            statusProgress.Report($"Тестируем {kind}…");
            var speed = await MeasureEncoderSpeedAsync(paths.FFmpegExePath, HardwareEncoderNames.For(kind), cancellationToken);
            if (speed is double hwSpeed)
                results.Add(new BenchmarkResult(kind.ToString(), hwSpeed));
        }

        var hardwareInfo = _hardwareInfoProvider.GetHardwareInfo();
        var recommended = BenchmarkRecommendation.RecommendedConcurrency(hardwareInfo.LogicalProcessorCount, availableHardware.Count > 0);

        return new BenchmarkReport(results, recommended);
    }

    private static async Task<double?> MeasureEncoderSpeedAsync(string ffmpegExePath, string encoderName, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo(ffmpegExePath)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in new[] { "-f", "lavfi", "-i", $"testsrc=duration={ClipDurationSeconds}:size=1280x720:rate=30", "-c:v", encoderName, "-f", "null", "-" })
            psi.ArgumentList.Add(arg);

        var stopwatch = Stopwatch.StartNew();
        using var process = Process.Start(psi);
        if (process is null) return null;

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await Task.WhenAll(stdoutTask, stderrTask);
        await process.WaitForExitAsync(cancellationToken);
        stopwatch.Stop();

        if (process.ExitCode != 0) return null;
        var elapsedSeconds = stopwatch.Elapsed.TotalSeconds;
        return elapsedSeconds > 0 ? ClipDurationSeconds / elapsedSeconds : null;
    }
}
```

- [ ] **Step 2: Write and run a real integration smoke test**

`tests/ApriConverter.Tests/FFmpegHardwareBenchmarkServiceTests.cs`:
```csharp
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using ApriConverter.FFmpeg;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FakeHardwareInfoProviderForBenchmarkTests : IHardwareInfoProvider
{
    public HardwareInfo GetHardwareInfo() => new("Test CPU", Array.Empty<string>(), 8_589_934_592, 8);
}

public class FFmpegHardwareBenchmarkServiceTests : IDisposable
{
    private readonly string _repoRoot;
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"apriconverter-benchmark-{Guid.NewGuid()}.json");
    private readonly bool _ffmpegAvailable;

    public FFmpegHardwareBenchmarkServiceTests()
    {
        _repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        _ffmpegAvailable = File.Exists(Path.Combine(_repoRoot, "tools", "ffmpeg", "ffmpeg.exe"));
    }

    [SkippableFact]
    public async Task RunAsync_RealFFmpeg_ReturnsAtLeastTheSoftwareEncoderResult()
    {
        Skip.If(!_ffmpegAvailable, "tools/ffmpeg binaries not present — see tools/ffmpeg/README.md");

        var settingsStore = new JsonSettingsStore(_settingsFile);
        var locator = new FFmpegLocator(_repoRoot, settingsStore);
        var probe = new FFmpegHardwareEncoderProbe(locator);
        var service = new FFmpegHardwareBenchmarkService(locator, probe, new FakeHardwareInfoProviderForBenchmarkTests());
        var statusMessages = new List<string>();

        var report = await service.RunAsync(new Progress<string>(statusMessages.Add));

        report.Results.Should().Contain(r => r.EncoderLabel == "CPU (libx264)" && r.RealtimeMultiplier > 0);
        report.RecommendedConcurrency.Should().BeGreaterThan(0);
        statusMessages.Should().NotBeEmpty();
    }

    public void Dispose()
    {
        if (File.Exists(_settingsFile)) File.Delete(_settingsFile);
    }
}
```

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegHardwareBenchmarkServiceTests`
Expected: PASS (1 test, real encoding — allow it a little wall-clock time), or SKIPPED if binaries absent.

- [ ] **Step 3: Commit**

```bash
git add src/ApriConverter.FFmpeg/FFmpegHardwareBenchmarkService.cs tests/ApriConverter.Tests/FFmpegHardwareBenchmarkServiceTests.cs
git commit -m "feat(ffmpeg): add FFmpegHardwareBenchmarkService"
```

---

### Task 9: Expand BuiltInPresets with device/social presets

**Files:**
- Modify: `src/ApriConverter.Core/BuiltInPresets.cs`
- Modify: `tests/ApriConverter.Tests/BuiltInPresetsTests.cs`

**Interfaces:**
- Consumes: `Preset`, `EncodingSettings` (Phase 1).
- Produces: `BuiltInPresets.All` now has 12 entries instead of 5 — consumed by `OutputSettingsViewModel`/`MainWindow.xaml` preset cards (already wired, no changes needed there beyond Task 15's scroll-fit fix).

- [ ] **Step 1: Write the failing test**

Add to `tests/ApriConverter.Tests/BuiltInPresetsTests.cs` (inside the existing class), and update the existing count assertion:
```csharp
    [Fact]
    public void All_ContainsTwelveDistinctlyNamedPresets()
    {
        BuiltInPresets.All.Should().HaveCount(12);
        BuiltInPresets.All.Select(p => p.Name).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void InstagramReels_And_TikTok_BothTargetVerticalNineBySixteen()
    {
        var reels = BuiltInPresets.All.Single(p => p.Name == "Instagram Reels");
        var tiktok = BuiltInPresets.All.Single(p => p.Name == "TikTok");

        reels.Settings.Width.Should().Be(1080);
        reels.Settings.Height.Should().Be(1920);
        tiktok.Settings.Width.Should().Be(1080);
        tiktok.Settings.Height.Should().Be(1920);
    }

    [Fact]
    public void IPhonePreset_UsesH265ForBetterCompressionOnAppleHardware()
    {
        var preset = BuiltInPresets.All.Single(p => p.Name == "iPhone");
        preset.Settings.VideoCodec.Should().Be(VideoCodec.H265);
    }
```
Replace the existing `All_ContainsFiveDistinctlyNamedPresets` test's body (rename it to `All_ContainsTwelveDistinctlyNamedPresets` as shown above — don't leave both, the old count assertion is now wrong).

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter BuiltInPresetsTests`
Expected: FAIL — count is still 5, "iPhone"/"TikTok" presets don't exist yet.

- [ ] **Step 3: Add the 7 new presets**

In `src/ApriConverter.Core/BuiltInPresets.cs`, add these 7 entries to the `new[] { ... }` array in `BuiltInPresets.All`, after the existing "Максимальное качество" entry (before the closing `};`):
```csharp
        new Preset
        {
            Name = "iPhone",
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
```
(Remember the trailing comma after the existing "Максимальное качество" preset's closing `}` needs to be added, since it's no longer the last array element.)

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter BuiltInPresetsTests`
Expected: PASS (5 tests: the 2 pre-existing per-preset checks + the 3 above, with the count test renamed).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.Core/BuiltInPresets.cs tests/ApriConverter.Tests/BuiltInPresetsTests.cs
git commit -m "feat(core): expand BuiltInPresets with device and social presets"
```

---

### Task 10: QueueViewModel — parallel scheduling with auto-advance

**Files:**
- Modify: `src/ApriConverter.App/ViewModels/QueueViewModel.cs`
- Modify: `tests/ApriConverter.Tests/QueueViewModelTests.cs`

**Interfaces:**
- Consumes: `ConversionQueue` (Phase 1, unchanged), `HardwareEncoderKind` (Task 1).
- Produces: `QueueViewModel.Configure(int maxConcurrency, int maxSimultaneousGpuJobs)`, `[RelayCommand] StartQueueAsync()` (replaces `StartNextAsync`/`StartNextCommand` — **rename, not addition**), `[RelayCommand] PauseAll()` (new) — consumed by `SettingsViewModel`/`App.xaml.cs` (Task 12/13) and `MainWindow.xaml` (Task 15, which must update its `Queue.StartNextCommand` and "Pause all" bindings to match).

This is the highest-risk task in the plan — take the extra care the spec calls for.

- [ ] **Step 1: Write the failing tests for parallel behavior**

Add to `tests/ApriConverter.Tests/QueueViewModelTests.cs`. First, extend the existing `FakeConversionEngine` (file-scoped in that test file) so tests can control exactly when each fake job "finishes" — replace its `RunAsync` body with a version driven by a per-job `TaskCompletionSource`, so tests can complete jobs in a controlled order:
```csharp
file sealed class ControllableFakeConversionEngine : IConversionEngine
{
    private readonly Dictionary<Guid, TaskCompletionSource> _gates = new();
    public List<ConversionJob> StartedJobs { get; } = new();

    public TaskCompletionSource GateFor(Guid jobId)
    {
        if (!_gates.TryGetValue(jobId, out var tcs))
        {
            tcs = new TaskCompletionSource();
            _gates[jobId] = tcs;
        }
        return tcs;
    }

    public async Task RunAsync(ConversionJob job, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        StartedJobs.Add(job);
        var gate = GateFor(job.Id);
        using var registration = cancellationToken.Register(() => gate.TrySetCanceled(cancellationToken));
        await gate.Task;
    }
}
```

Then add these tests (in `QueueViewModelTests`):
```csharp
    [Fact]
    public async Task StartQueueAsync_ConcurrencyTwo_StartsTwoJobsSimultaneously()
    {
        var engine = new ControllableFakeConversionEngine();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), engine, outputSettings);
        vm.Configure(maxConcurrency: 2, maxSimultaneousGpuJobs: 1);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        await vm.AddFileCommand.ExecuteAsync("C:\\b.mp4");
        await vm.AddFileCommand.ExecuteAsync("C:\\c.mp4");

        var startTask = vm.StartQueueCommand.ExecuteAsync(null);
        await Task.Delay(20); // let the synchronous prefix of both jobs run

        engine.StartedJobs.Should().HaveCount(2);
        vm.Items.Count(i => i.Status == JobStatus.Running).Should().Be(2);
        vm.Items.Count(i => i.Status == JobStatus.Queued).Should().Be(1);

        // Clean up: release both started jobs so the test doesn't hang.
        foreach (var job in engine.StartedJobs.ToList())
            engine.GateFor(job.Id).TrySetResult();
        await startTask;
    }

    [Fact]
    public async Task StartQueueAsync_JobFinishes_AutomaticallyStartsNextQueuedJob()
    {
        var engine = new ControllableFakeConversionEngine();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), engine, outputSettings);
        vm.Configure(maxConcurrency: 1, maxSimultaneousGpuJobs: 1);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        await vm.AddFileCommand.ExecuteAsync("C:\\b.mp4");

        var startTask = vm.StartQueueCommand.ExecuteAsync(null);
        await Task.Delay(20);
        engine.StartedJobs.Should().HaveCount(1);

        engine.GateFor(engine.StartedJobs[0].Id).TrySetResult();
        await Task.Delay(20); // let the finally-block's auto-advance run

        engine.StartedJobs.Should().HaveCount(2);
        vm.Items[0].Status.Should().Be(JobStatus.Completed);
        vm.Items[1].Status.Should().Be(JobStatus.Running);

        engine.GateFor(engine.StartedJobs[1].Id).TrySetResult();
        await startTask;
    }

    [Fact]
    public async Task StartQueueAsync_GpuJobLimitReached_SkipsToNextCpuJob()
    {
        var engine = new ControllableFakeConversionEngine();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All)
        {
            OutputFolder = "C:\\Output",
            HardwareAccel = HardwareEncoderKind.NvencH264
        };
        var vm = new QueueViewModel(new FakeMediaProbe(), engine, outputSettings);
        vm.Configure(maxConcurrency: 2, maxSimultaneousGpuJobs: 1);
        await vm.AddFileCommand.ExecuteAsync("C:\\gpu-a.mp4"); // added while HardwareAccel is set -> GPU job
        outputSettings.HardwareAccel = null;
        await vm.AddFileCommand.ExecuteAsync("C:\\cpu-b.mp4"); // added after clearing -> CPU job
        outputSettings.HardwareAccel = HardwareEncoderKind.NvencH264;
        await vm.AddFileCommand.ExecuteAsync("C:\\gpu-c.mp4"); // GPU job again

        var startTask = vm.StartQueueCommand.ExecuteAsync(null);
        await Task.Delay(20);

        // With maxConcurrency=2 but maxSimultaneousGpuJobs=1: exactly one GPU job (gpu-a)
        // and the one CPU job (cpu-b) should be running — gpu-c must wait, even though a
        // concurrency slot is technically free, because the GPU slot isn't.
        vm.Items[0].Status.Should().Be(JobStatus.Running); // gpu-a
        vm.Items[1].Status.Should().Be(JobStatus.Running); // cpu-b
        vm.Items[2].Status.Should().Be(JobStatus.Queued);  // gpu-c, waiting for a GPU slot

        foreach (var job in engine.StartedJobs.ToList())
            engine.GateFor(job.Id).TrySetResult();
        await startTask;
    }

    [Fact]
    public async Task RunJobAsync_LivePanelHardwareAccelChangedAfterAdd_DoesNotOverrideJobsOriginalChoice()
    {
        // Regression test for the re-materialization/GPU-limit conflict found during this
        // plan's self-review: a job added as "CPU" must still run as "CPU" even if the live
        // settings panel now says "GPU" by the time it actually starts — otherwise the GPU
        // concurrency limit could be silently exceeded. Bitrate, meanwhile, SHOULD still pick
        // up live changes (that's the Phase 1 behavior this must not regress).
        var engine = new ControllableFakeConversionEngine();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), engine, outputSettings);
        vm.Configure(maxConcurrency: 1, maxSimultaneousGpuJobs: 1);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4"); // added with HardwareAccel = null (default)

        outputSettings.HardwareAccel = HardwareEncoderKind.NvencH264; // changed AFTER add, before start
        outputSettings.VideoBitrateKbps = 9999; // also changed after add — this one SHOULD apply

        var startTask = vm.StartQueueCommand.ExecuteAsync(null);
        await Task.Delay(20);

        engine.StartedJobs.Should().ContainSingle();
        engine.StartedJobs[0].Encoding.HardwareAccel.Should().BeNull("the job was scheduled as CPU and must not silently become a GPU job at run time");
        engine.StartedJobs[0].Encoding.VideoBitrateKbps.Should().Be(9999, "non-scheduling fields still pick up live settings changes, per the Phase 1 fix");

        engine.GateFor(engine.StartedJobs[0].Id).TrySetResult();
        await startTask;
    }

    [Fact]
    public async Task CancelJob_OneOfSeveralRunningJobs_CancelsOnlyThatJob()
    {
        var engine = new ControllableFakeConversionEngine();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), engine, outputSettings);
        vm.Configure(maxConcurrency: 2, maxSimultaneousGpuJobs: 1);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        await vm.AddFileCommand.ExecuteAsync("C:\\b.mp4");
        var startTask = vm.StartQueueCommand.ExecuteAsync(null);
        await Task.Delay(20);

        vm.CancelJobCommand.Execute(vm.Items[0].JobId);
        await Task.Delay(20);

        vm.Items[0].Status.Should().Be(JobStatus.Cancelled);
        vm.Items[1].Status.Should().Be(JobStatus.Running); // untouched

        engine.GateFor(vm.Items[1].JobId).TrySetResult();
        await startTask;
    }
```
(`FakeMediaProbe` is the existing file-scoped fake already in this test file from Phase 1 — reuse it as-is.)

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter QueueViewModelTests`
Expected: FAIL — `Configure`, `StartQueueCommand` don't exist yet (old `StartNextCommand`/single-job model still in place).

- [ ] **Step 3: Rewrite QueueViewModel for parallel scheduling**

Replace the full contents of `src/ApriConverter.App/ViewModels/QueueViewModel.cs` with:
```csharp
using System.Collections.ObjectModel;
using System.IO;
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
    private readonly Dictionary<Guid, CancellationTokenSource> _runningJobs = new();
    private int _maxConcurrency = 1;
    private int _maxSimultaneousGpuJobs = 1;

    public ObservableCollection<JobItemViewModel> Items { get; } = new();

    /// <summary>True once at least one file has been added — drives Empty vs. Queue/Progress view state.</summary>
    [ObservableProperty] private bool _hasItems;

    /// <summary>True while at least one job is actively running — drives the Queue vs. (dark) Progress view state.</summary>
    [ObservableProperty] private bool _isConverting;

    /// <summary>Average progress (0-100) across all currently running jobs.</summary>
    [ObservableProperty] private double _overallProgressPercent;

    /// <summary>Raised whenever a job finishes (Completed or Failed), for History to record it.</summary>
    public event EventHandler<JobItemViewModel>? JobFinished;

    public bool ShowEmptyState => !HasItems;
    public bool ShowQueueTable => HasItems && !IsConverting;
    public bool ShowProgress => IsConverting;

    partial void OnHasItemsChanged(bool value) => RaiseViewStateChanged();
    partial void OnIsConvertingChanged(bool value) => RaiseViewStateChanged();

    private void RaiseViewStateChanged()
    {
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowQueueTable));
        OnPropertyChanged(nameof(ShowProgress));
    }

    public QueueViewModel(IMediaProbe mediaProbe, IConversionEngine engine, OutputSettingsViewModel outputSettings)
    {
        _mediaProbe = mediaProbe;
        _engine = engine;
        _outputSettings = outputSettings;
        Items.CollectionChanged += (_, _) => HasItems = Items.Count > 0;
    }

    /// <summary>Sets the concurrency limits from AppSettings — called once at startup and again
    /// whenever Settings are saved. Values below 1 are clamped up to 1 (never zero concurrency).</summary>
    public void Configure(int maxConcurrency, int maxSimultaneousGpuJobs)
    {
        _maxConcurrency = Math.Max(1, maxConcurrency);
        _maxSimultaneousGpuJobs = Math.Max(1, maxSimultaneousGpuJobs);
    }

    [RelayCommand]
    public async Task AddFileAsync(string filePath)
    {
        var mediaFile = await _mediaProbe.ProbeAsync(filePath);
        _outputSettings.SourceDuration = mediaFile.Duration;
        var job = new ConversionJob
        {
            Source = mediaFile,
            Encoding = _outputSettings.ToEncodingSettings(),
            OutputFilePath = BuildOutputPath(mediaFile)
        };
        _queue.Add(job);
        Items.Add(new JobItemViewModel(job));
    }

    /// <summary>Fills every free concurrency slot with the next runnable queued job, respecting
    /// the GPU-job limit. Called explicitly by the "Convert all" button, and automatically by
    /// each job's completion so the queue keeps itself moving without further clicks.</summary>
    [RelayCommand]
    public async Task StartQueueAsync()
    {
        while (_runningJobs.Count < _maxConcurrency)
        {
            var job = SelectNextRunnableJob();
            if (job is null) break;
            _ = RunJobAsync(job);
        }
        await Task.CompletedTask;
    }

    private ConversionJob? SelectNextRunnableJob()
    {
        var runningGpuCount = _runningJobs.Keys.Count(id => _queue.Jobs.First(j => j.Id == id).Encoding.HardwareAccel is not null);
        foreach (var job in _queue.Jobs.Where(j => j.Status == JobStatus.Queued))
        {
            var isGpuJob = job.Encoding.HardwareAccel is not null;
            if (isGpuJob && runningGpuCount >= _maxSimultaneousGpuJobs)
                continue; // GPU slots full — this job waits, keep looking for a CPU job instead
            return job;
        }
        return null;
    }

    private async Task RunJobAsync(ConversionJob job)
    {
        // Re-materialize most fields from the live settings panel so a job started later
        // reflects bitrate/preset/output-folder changes made after it was queued (the Phase 1
        // fix for "queued jobs ignore later settings changes"). Deliberately EXCLUDE
        // HardwareAccel/MaxThreads/ProcessPriority from this refresh: those are resource-
        // scheduling decisions already made correctly at add-time (see AddFileAsync, which
        // captures whatever HardwareAccelSelector decided then) — re-pulling them from the
        // live panel here could silently turn a job SelectNextRunnableJob scheduled as "CPU"
        // into a real GPU job the moment it starts, exceeding MaxSimultaneousGpuJobs in
        // practice even though the scheduler correctly enforced the limit at selection time.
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
        job.OutputFilePath = BuildOutputPath(job.Source);

        job.Status = JobStatus.Running;
        var cts = new CancellationTokenSource();
        _runningJobs[job.Id] = cts;
        IsConverting = _runningJobs.Count > 0;

        var itemVm = Items.First(i => i.JobId == job.Id);
        itemVm.RefreshFromJob();

        var progress = new Progress<ConversionProgress>(p =>
        {
            job.ProgressPercent = p.PercentComplete;
            job.Eta = p.Eta;
            RecalculateOverallProgress();
            itemVm.RefreshFromJob();
        });

        try
        {
            await _engine.RunAsync(job, progress, cts.Token);
            job.Status = JobStatus.Completed;
        }
        catch (OperationCanceledException)
        {
            if (job.Status != JobStatus.Paused)
                job.Status = JobStatus.Cancelled;
        }
        catch (FFmpegConversionException ex)
        {
            if (job.Encoding.HardwareAccel is not null)
            {
                // Fall back to software encoding once — see spec §3.3. VideoCodec is left
                // unchanged (H264/H265); FFmpegArgumentBuilder maps it to libx264/libx265
                // automatically once HardwareAccel is null.
                job.Encoding = job.Encoding with { HardwareAccel = null };
                job.Status = JobStatus.Queued;
                _runningJobs.Remove(job.Id);
                await RunJobAsync(job);
                return;
            }
            job.Status = JobStatus.Failed;
            job.ErrorMessage = FFmpegErrorTranslator.Translate(ex.RawFFmpegOutput);
        }
        catch (Exception ex)
        {
            job.Status = JobStatus.Failed;
            job.ErrorMessage = FFmpegErrorTranslator.Translate(ex.Message);
        }
        finally
        {
            itemVm.RefreshFromJob();
            _runningJobs.Remove(job.Id);
            IsConverting = _runningJobs.Count > 0;
            RecalculateOverallProgress();
            if (job.Status is JobStatus.Completed or JobStatus.Failed)
                JobFinished?.Invoke(this, itemVm);
            await StartQueueAsync();
        }
    }

    private void RecalculateOverallProgress()
    {
        var running = _runningJobs.Keys.Select(id => _queue.Jobs.First(j => j.Id == id)).ToList();
        OverallProgressPercent = running.Count == 0 ? 0 : running.Average(j => j.ProgressPercent);
    }

    [RelayCommand]
    public void CancelJob(Guid jobId)
    {
        _queue.Cancel(jobId);
        var item = Items.First(i => i.JobId == jobId);
        var job = _queue.Jobs.First(j => j.Id == jobId);
        if (job.Status == JobStatus.Cancelled && _runningJobs.TryGetValue(jobId, out var cts))
            cts.Cancel();
        item.RefreshFromJob();
    }

    /// <summary>
    /// Stops one running job and marks it Paused. Phase 1 does not implement FFmpeg's
    /// partial-resume (-ss based) behavior — <see cref="ResumeJob"/> restarts from the
    /// beginning instead. Unchanged from Phase 1 except it now looks up the job's own
    /// CancellationTokenSource in the running-jobs dictionary instead of a single shared field.
    /// </summary>
    [RelayCommand]
    public void PauseJob(Guid jobId)
    {
        var job = _queue.Jobs.FirstOrDefault(j => j.Id == jobId);
        if (job is null || job.Status != JobStatus.Running) return;
        job.Status = JobStatus.Paused;
        if (_runningJobs.TryGetValue(jobId, out var cts))
            cts.Cancel();
        Items.First(i => i.JobId == jobId).RefreshFromJob();
    }

    /// <summary>Pauses every currently running job — backs the "Pause all" button, which now
    /// means something real since multiple jobs can run at once.</summary>
    [RelayCommand]
    public void PauseAll()
    {
        foreach (var jobId in _runningJobs.Keys.ToList())
            PauseJob(jobId);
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

Note the hardware-fallback branch sets `job.Status = JobStatus.Queued` before recursing into `RunJobAsync(job)` — this is deliberate: `RunJobAsync` immediately sets `Status = Running` again at its top, so this is just satisfying the "must be Queued before Running" mental model for anyone reading the status transitions; functionally the recursive call proceeds immediately either way.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter QueueViewModelTests`
Expected: PASS — all pre-existing Phase 1 QueueViewModelTests plus the new ones above. Note: this task **renames** `StartNextCommand` to `StartQueueCommand` and the underlying method from `StartNextAsync` to `StartQueueAsync` — the pre-existing Phase 1 tests `StartNextAsync_SuccessfulConversion_EndsInCompletedWithFullProgress` and `StartNextAsync_FailedConversion_SetsFailedStatusWithTranslatedMessage` (and the pause/resume race test) must be updated to call `vm.StartQueueCommand.ExecuteAsync(null)` instead of `vm.StartNextCommand.ExecuteAsync(null)` — find every `StartNextCommand` reference in `QueueViewModelTests.cs` via a search and rename it before running.

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.App/ViewModels/QueueViewModel.cs tests/ApriConverter.Tests/QueueViewModelTests.cs
git commit -m "feat(app): rewrite QueueViewModel for real parallel scheduling with auto-advance"
```

---

### Task 11: OutputSettingsViewModel — target-size mode and hardware acceleration

**Files:**
- Modify: `src/ApriConverter.App/ViewModels/OutputSettingsViewModel.cs`
- Modify: `tests/ApriConverter.Tests/OutputSettingsViewModelTests.cs`

**Interfaces:**
- Consumes: `SizeEstimator.CalculateBitrateForTargetSize` (Task 2), `HardwareAccelSelector.Select` (Task 4), `HardwareCapabilities` (Task 1), `ISettingsStore` (Phase 1).
- Produces: `OutputSettingsViewModel.TargetSizeMode/TargetSizeMb/HardwareAccel/MaxThreads/ProcessPriority`, `RefreshHardwareAccel()` — consumed by `QueueViewModel` (via `ToEncodingSettings()`, already wired), `MainViewModel`/`App.xaml.cs` (Task 13, calls `RefreshHardwareAccel()` after detection completes and after Settings save).

- [ ] **Step 1: Write the failing tests**

Add to `tests/ApriConverter.Tests/OutputSettingsViewModelTests.cs` (inside the existing class). First add a fake settings store and hardware capabilities helper at file scope if not already present:
```csharp
file sealed class FakeSettingsStoreForOutputSettingsTests : ISettingsStore
{
    public AppSettings CurrentSettings { get; set; } = new();
    public AppSettings Load() => CurrentSettings;
    public void Save(AppSettings settings) => CurrentSettings = settings;
}
```
Then the tests:
```csharp
    [Fact]
    public void TargetSizeMode_On_ComputesVideoBitrateFromTargetSize()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
        {
            SourceDuration = TimeSpan.FromSeconds(60),
            AudioBitrateKbps = 128
        };

        vm.TargetSizeMode = true;
        vm.TargetSizeMb = 25;

        vm.VideoBitrateKbps.Should().Be(SizeEstimator.CalculateBitrateForTargetSize(TimeSpan.FromSeconds(60), 25L * 1024 * 1024, 128));
        vm.EstimatedSizeBytes.Should().Be(25L * 1024 * 1024);
    }

    [Fact]
    public void TargetSizeMode_Off_UsesRegularBitrateEstimate()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
        {
            SourceDuration = TimeSpan.FromSeconds(60),
            VideoBitrateKbps = 4000,
            AudioBitrateKbps = 128
        };

        vm.TargetSizeMode.Should().BeFalse();
        vm.EstimatedSizeBytes.Should().Be(SizeEstimator.EstimateBytes(TimeSpan.FromSeconds(60), 4000, 128));
    }

    [Fact]
    public void RefreshHardwareAccel_GpuEnabledAndEncoderAvailable_SetsHardwareAccel()
    {
        var capabilities = new HardwareCapabilities();
        var settingsStore = new FakeSettingsStoreForOutputSettingsTests
        {
            CurrentSettings = new AppSettings { GpuAcceleration = true, PreferredHardwareAccel = "Auto" }
        };
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, capabilities, settingsStore) { VideoCodec = VideoCodec.H264 };

        // Simulate detection completing with NVENC available.
        typeof(HardwareCapabilities).GetProperty(nameof(HardwareCapabilities.AvailableEncoders))!
            .SetValue(capabilities, new[] { HardwareEncoderKind.NvencH264 });
        vm.RefreshHardwareAccel();

        vm.HardwareAccel.Should().Be(HardwareEncoderKind.NvencH264);
    }

    [Fact]
    public void RefreshHardwareAccel_GpuDisabled_ClearsHardwareAccel()
    {
        var capabilities = new HardwareCapabilities();
        var settingsStore = new FakeSettingsStoreForOutputSettingsTests
        {
            CurrentSettings = new AppSettings { GpuAcceleration = false }
        };
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, capabilities, settingsStore) { VideoCodec = VideoCodec.H264 };

        vm.RefreshHardwareAccel();

        vm.HardwareAccel.Should().BeNull();
    }

    [Fact]
    public void ToEncodingSettings_IncludesHardwareAccelAndMaxThreadsAndProcessPriority()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
        {
            Container = ContainerFormat.Mp4,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Aac,
            VideoBitrateKbps = 4000,
            AudioBitrateKbps = 128,
            HardwareAccel = HardwareEncoderKind.NvencH264,
            MaxThreads = 4,
            ProcessPriority = System.Diagnostics.ProcessPriorityClass.AboveNormal
        };

        var settings = vm.ToEncodingSettings();

        settings.HardwareAccel.Should().Be(HardwareEncoderKind.NvencH264);
        settings.MaxThreads.Should().Be(4);
        settings.ProcessPriority.Should().Be(System.Diagnostics.ProcessPriorityClass.AboveNormal);
    }
```
Note: `HardwareCapabilities.AvailableEncoders` has a private setter — the test above uses reflection to simulate detection completing without needing a real `IHardwareEncoderProbe`; this is acceptable test-only reflection use since `HardwareCapabilities` deliberately keeps its setter private for production callers (only `DetectAsync` should mutate it).

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter OutputSettingsViewModelTests`
Expected: FAIL — constructor signature mismatch (still 1-arg), `TargetSizeMode`/`RefreshHardwareAccel` don't exist.

- [ ] **Step 3: Modify the implementation**

Replace the full contents of `src/ApriConverter.App/ViewModels/OutputSettingsViewModel.cs` with:
```csharp
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace ApriConverter.App.ViewModels;

public partial class OutputSettingsViewModel : ObservableObject
{
    private readonly HardwareCapabilities _hardwareCapabilities;
    private readonly ISettingsStore _settingsStore;
    private bool _isRecalculating;

    /// <summary>Backs the "Output settings" modal (the format-picker dialog from the design
    /// handoff) — opened from the Convert/Queue screen, closed by Cancel or Apply.</summary>
    [ObservableProperty] private bool _isDialogOpen;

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

    /// <summary>When true, VideoBitrateKbps is computed from TargetSizeMb instead of being
    /// set directly by the user (the bitrate slider is hidden in the dialog in this mode).</summary>
    [ObservableProperty] private bool _targetSizeMode;
    [ObservableProperty] private int _targetSizeMb = 25;

    [ObservableProperty] private HardwareEncoderKind? _hardwareAccel;
    [ObservableProperty] private int? _maxThreads;
    [ObservableProperty] private System.Diagnostics.ProcessPriorityClass _processPriority = System.Diagnostics.ProcessPriorityClass.Normal;

    public IReadOnlyList<Preset> Presets { get; }

    public OutputSettingsViewModel(IReadOnlyList<Preset> presets, HardwareCapabilities hardwareCapabilities, ISettingsStore settingsStore)
    {
        Presets = presets;
        _hardwareCapabilities = hardwareCapabilities;
        _settingsStore = settingsStore;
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
    partial void OnTargetSizeModeChanged(bool value) => RecalculateEstimate();
    partial void OnTargetSizeMbChanged(int value) => RecalculateEstimate();
    partial void OnVideoCodecChanged(VideoCodec value) => RefreshHardwareAccel();

    private void RecalculateEstimate()
    {
        if (_isRecalculating) return;
        _isRecalculating = true;
        try
        {
            if (TargetSizeMode)
            {
                VideoBitrateKbps = SizeEstimator.CalculateBitrateForTargetSize(SourceDuration, (long)TargetSizeMb * 1024 * 1024, AudioBitrateKbps);
                EstimatedSizeBytes = (long)TargetSizeMb * 1024 * 1024;
            }
            else
            {
                EstimatedSizeBytes = SizeEstimator.EstimateBytes(SourceDuration, VideoBitrateKbps, AudioBitrateKbps);
            }
        }
        finally
        {
            _isRecalculating = false;
        }
    }

    /// <summary>Re-derives HardwareAccel from current settings + detected capabilities. Call
    /// after hardware detection completes at startup, and after Settings are saved (the GPU
    /// toggle or preferred vendor may have changed).</summary>
    public void RefreshHardwareAccel()
    {
        var settings = _settingsStore.Load();
        HardwareAccel = HardwareAccelSelector.Select(VideoCodec, settings.GpuAcceleration, settings.PreferredHardwareAccel, _hardwareCapabilities.AvailableEncoders);
    }

    [RelayCommand]
    private void OpenDialog() => IsDialogOpen = true;

    [RelayCommand]
    private void CloseDialog() => IsDialogOpen = false;

    [RelayCommand]
    private void BrowseOutputFolder()
    {
        var dialog = new OpenFolderDialog { InitialDirectory = OutputFolder };
        if (dialog.ShowDialog() == true)
            OutputFolder = dialog.FolderName;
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
        Fps = Fps,
        HardwareAccel = HardwareAccel,
        MaxThreads = MaxThreads,
        ProcessPriority = ProcessPriority
    };
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter OutputSettingsViewModelTests`
Expected: PASS — all pre-existing Phase 1 tests plus the 5 new ones. **Every other test file that constructs `OutputSettingsViewModel` with the old 1-argument constructor will now fail to compile** — this includes `QueueViewModelTests.cs` (Task 10 already updated it, since Task 10 runs before this one in the plan... but Task 10 was written and executed BEFORE this task changes the constructor). Handle this by also updating, in this task, every remaining `new OutputSettingsViewModel(BuiltInPresets.All)` call across the test suite to `new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())` — search for `new OutputSettingsViewModel(` across `tests/ApriConverter.Tests/*.cs` and fix every remaining call site so the whole suite compiles. Use a real `ISettingsStore` fake (like `FakeSettingsStoreForOutputSettingsTests` above, or a plain `JsonSettingsStore` pointed at a throwaway temp file) in whichever test files need it — either is fine, whichever is less code in that file's context.

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.App/ViewModels/OutputSettingsViewModel.cs tests/ApriConverter.Tests/OutputSettingsViewModelTests.cs tests/ApriConverter.Tests/QueueViewModelTests.cs tests/ApriConverter.Tests/MainViewModelTests.cs
git commit -m "feat(app): add target-size compression mode and hardware-accel selection to OutputSettingsViewModel"
```
(Add any other test files this task's constructor-signature change touched, beyond the two named above — check `dotnet build` output for the full list before committing.)

---

### Task 12: SettingsViewModel — new performance/resource fields

**Files:**
- Modify: `src/ApriConverter.App/ViewModels/SettingsViewModel.cs`
- Test: `tests/ApriConverter.Tests/SettingsViewModelTests.cs`

**Interfaces:**
- Consumes: `AppSettings.PreferredHardwareAccel/MaxCpuThreads/ProcessPriority/MaxSimultaneousGpuJobs` (Task 1), `OutputSettingsViewModel.RefreshHardwareAccel()` (Task 11), `QueueViewModel.Configure` (Task 10).
- Produces: `SettingsViewModel.PreferredHardwareAccel/MaxCpuThreads/ProcessPriorityLabel/MaxSimultaneousGpuJobs`, extended `Save()` — consumed by `MainWindow.xaml` (Task 14).

- [ ] **Step 1: Write the failing test**

This is the first dedicated test file for `SettingsViewModel` (Phase 1 had none — its behavior was only exercised indirectly). Create `tests/ApriConverter.Tests/SettingsViewModelTests.cs`:
```csharp
using ApriConverter.App.Abstractions;
using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FakeThemeServiceForSettingsTests : IThemeService
{
    public void ApplyTheme(string themeName) { }
}

public class SettingsViewModelTests : IDisposable
{
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"apriconverter-settings-vm-{Guid.NewGuid()}.json");

    private (SettingsViewModel Settings, ISettingsStore Store) Make()
    {
        var store = new JsonSettingsStore(_settingsFile);
        var navigation = new NavigationViewModel();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), store);
        var queue = new QueueViewModel(new ThrowingMediaProbe(), new ThrowingConversionEngine(), outputSettings);
        var hardwareInfo = new HardwareInfoViewModel(new FixedHardwareInfoProvider());
        var history = new HistoryViewModel();
        var mainViewModel = new MainViewModel(navigation, queue, outputSettings, hardwareInfo, history, store, new FakeThemeServiceForSettingsTests());
        return (mainViewModel.Settings, store);
    }

    [Fact]
    public void Constructor_LoadsPerformanceFieldsFromStore()
    {
        var store = new JsonSettingsStore(_settingsFile);
        store.Save(new AppSettings { PreferredHardwareAccel = "Nvenc", MaxCpuThreads = 4, ProcessPriority = "High", MaxSimultaneousGpuJobs = 2 });

        var (settings, _) = Make();

        settings.PreferredHardwareAccel.Should().Be("Nvenc");
        settings.MaxCpuThreads.Should().Be(4);
        settings.ProcessPriority.Should().Be("High");
        settings.MaxSimultaneousGpuJobs.Should().Be(2);
    }

    [Fact]
    public void Save_PersistsPerformanceFields()
    {
        var (settings, store) = Make();
        settings.PreferredHardwareAccel = "QuickSync";
        settings.MaxCpuThreads = 8;
        settings.ProcessPriority = "BelowNormal";
        settings.MaxSimultaneousGpuJobs = 3;

        settings.SaveCommand.Execute(null);

        var loaded = store.Load();
        loaded.PreferredHardwareAccel.Should().Be("QuickSync");
        loaded.MaxCpuThreads.Should().Be(8);
        loaded.ProcessPriority.Should().Be("BelowNormal");
        loaded.MaxSimultaneousGpuJobs.Should().Be(3);
    }

    public void Dispose()
    {
        if (File.Exists(_settingsFile)) File.Delete(_settingsFile);
    }
}

file sealed class ThrowingMediaProbe : IMediaProbe
{
    public Task<MediaFile> ProbeAsync(string filePath, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Not exercised in SettingsViewModel tests");
}

file sealed class ThrowingConversionEngine : IConversionEngine
{
    public Task RunAsync(ConversionJob job, IProgress<ConversionProgress> progress, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Not exercised in SettingsViewModel tests");
}

file sealed class FixedHardwareInfoProvider : IHardwareInfoProvider
{
    public HardwareInfo GetHardwareInfo() => new("Test CPU", Array.Empty<string>(), 8_589_934_592, 8);
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/ApriConverter.Tests --filter SettingsViewModelTests`
Expected: FAIL — `PreferredHardwareAccel`/`MaxCpuThreads`/`ProcessPriority`/`MaxSimultaneousGpuJobs` don't exist on `SettingsViewModel` yet.

- [ ] **Step 3: Modify the implementation**

In `src/ApriConverter.App/ViewModels/SettingsViewModel.cs`, add four fields after `_notifyWhenBatchFinishes`:
```csharp
    [ObservableProperty] private string _preferredHardwareAccel = "Auto";
    [ObservableProperty] private int? _maxCpuThreads;
    [ObservableProperty] private string _processPriority = "Normal";
    [ObservableProperty] private int _maxSimultaneousGpuJobs = 1;
```
In `LoadFromStore()`, add after `NotifyWhenBatchFinishes = settings.NotifyWhenBatchFinishes;`:
```csharp
        PreferredHardwareAccel = settings.PreferredHardwareAccel;
        MaxCpuThreads = settings.MaxCpuThreads;
        ProcessPriority = settings.ProcessPriority;
        MaxSimultaneousGpuJobs = settings.MaxSimultaneousGpuJobs;
```
In `Save()`, add after `settings.NotifyWhenBatchFinishes = NotifyWhenBatchFinishes;` and before `_settingsStore.Save(settings);`:
```csharp
        settings.PreferredHardwareAccel = PreferredHardwareAccel;
        settings.MaxCpuThreads = MaxCpuThreads;
        settings.ProcessPriority = ProcessPriority;
        settings.MaxSimultaneousGpuJobs = MaxSimultaneousGpuJobs;
```

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/ApriConverter.Tests --filter SettingsViewModelTests`
Expected: PASS (2 tests).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.App/ViewModels/SettingsViewModel.cs tests/ApriConverter.Tests/SettingsViewModelTests.cs
git commit -m "feat(app): add performance/resource fields to SettingsViewModel"
```

---

### Task 13: App.xaml.cs — DI wiring, startup detection, and settings-driven configuration

**Files:**
- Modify: `src/ApriConverter.App/App.xaml.cs`

**Interfaces:**
- Consumes: `HardwareCapabilities`, `IHardwareEncoderProbe`, `IHardwareBenchmarkService` (Task 1, 7, 8), `OutputSettingsViewModel.RefreshHardwareAccel()` (Task 11), `QueueViewModel.Configure()` (Task 10), `SettingsViewModel.Save` wiring point (Task 12).
- Produces: the running app's DI graph now includes hardware detection, wired so `QueueViewModel` and `OutputSettingsViewModel` reflect real capabilities and current settings — no downstream task consumes this directly, it's the composition root.

- [ ] **Step 1: Register the new services**

In `src/ApriConverter.App/App.xaml.cs`'s `ConfigureServices` block, add after `services.AddSingleton<IHardwareInfoProvider, WmiHardwareInfoProvider>();`:
```csharp
                services.AddSingleton<HardwareCapabilities>();
                services.AddSingleton<IHardwareEncoderProbe, FFmpegHardwareEncoderProbe>();
                services.AddSingleton<IHardwareBenchmarkService, FFmpegHardwareBenchmarkService>();
```
Add `using ApriConverter.Core;` (for `HardwareCapabilities`) to the file's usings if not already present via the existing `using ApriConverter.Core.Abstractions;`/`using ApriConverter.Core.Models;` lines — check first, `ApriConverter.Core` (the root namespace, not `.Abstractions`/`.Models`) is where `HardwareCapabilities`, `SizeEstimator`, `BuiltInPresets` etc. live, and `BuiltInPresets` is already referenced via `using ApriConverter.Core;` in this file per Phase 1 — so this using should already be present; just confirm.

- [ ] **Step 2: Kick off async hardware detection and wire settings-driven configuration at startup**

In `OnStartup`, replace:
```csharp
        var settings = Host.Services.GetRequiredService<ISettingsStore>().Load();
        System.Threading.Thread.CurrentThread.CurrentUICulture = new System.Globalization.CultureInfo(settings.Language);
        Host.Services.GetRequiredService<IThemeService>().ApplyTheme(settings.Theme);

        var mainWindow = Host.Services.GetRequiredService<MainWindow>();
        mainWindow.Show();
```
with:
```csharp
        var settings = Host.Services.GetRequiredService<ISettingsStore>().Load();
        System.Threading.Thread.CurrentThread.CurrentUICulture = new System.Globalization.CultureInfo(settings.Language);
        Host.Services.GetRequiredService<IThemeService>().ApplyTheme(settings.Theme);

        var queue = Host.Services.GetRequiredService<QueueViewModel>();
        queue.Configure(settings.SimultaneousConversions, settings.MaxSimultaneousGpuJobs);

        var mainWindow = Host.Services.GetRequiredService<MainWindow>();
        mainWindow.Show();

        // Hardware-encoder detection runs a handful of ~1s trial encodes — do it off the UI
        // thread and after the window is already visible, so first launch never feels stuck.
        _ = DetectHardwareCapabilitiesAsync();
```
Then add this new private method to the `App` class (e.g. right after `OnStartup`):
```csharp
    private async Task DetectHardwareCapabilitiesAsync()
    {
        var capabilities = Host.Services.GetRequiredService<HardwareCapabilities>();
        var probe = Host.Services.GetRequiredService<IHardwareEncoderProbe>();
        try
        {
            await capabilities.DetectAsync(probe);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Hardware encoder detection failed — continuing with software encoding only");
            return;
        }

        var outputSettings = Host.Services.GetRequiredService<OutputSettingsViewModel>();
        outputSettings.RefreshHardwareAccel();
    }
```
(`OutputSettingsViewModel` is a WPF-bound `ObservableObject`; setting its `HardwareAccel` property from a background-thread continuation is safe here specifically because `RefreshHardwareAccel()` itself does no UI work — it only sets a plain property, and CommunityToolkit's generated setters just raise `PropertyChanged`, which WPF's binding system marshals to the UI thread automatically for simple property-changed notifications. No explicit `Dispatcher.Invoke` needed.)

- [ ] **Step 3: Wire SettingsViewModel.Save to reconfigure the queue and refresh hardware accel**

`SettingsViewModel.Save()` (Task 12) already calls `_mainViewModel.ApplyTheme(Appearance)`. Add two more calls right after that line in `src/ApriConverter.App/ViewModels/SettingsViewModel.cs`'s `Save()` method:
```csharp
        _mainViewModel.Queue.Configure(SimultaneousConversions, MaxSimultaneousGpuJobs);
        _mainViewModel.OutputSettings.RefreshHardwareAccel();
```
(`MainViewModel.Queue` and `MainViewModel.OutputSettings` are already public properties from Phase 1 — no `MainViewModel` changes needed for this task.)

- [ ] **Step 4: Build and run the full suite**

Run: `dotnet build` then `dotnet test`
Expected: 0 build errors, full suite passes (this task only wires existing pieces together — no new test-visible behavior beyond what Tasks 10-12 already covered).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.App/App.xaml.cs src/ApriConverter.App/ViewModels/SettingsViewModel.cs
git commit -m "feat(app): wire hardware detection and settings-driven queue configuration into startup"
```

---

### Task 14: BenchmarkViewModel and Settings → Performance UI additions

**Files:**
- Create: `src/ApriConverter.App/ViewModels/BenchmarkViewModel.cs`
- Modify: `src/ApriConverter.App/MainWindow.xaml`

**Interfaces:**
- Consumes: `IHardwareBenchmarkService` (Task 8), `BenchmarkReport`/`BenchmarkResult` (Task 1), `SettingsViewModel` (Task 12, for the "Apply" action).
- Produces: `BenchmarkViewModel.RunCommand/IsRunning/StatusText/Results/RecommendedConcurrency/ApplyRecommendationCommand` — consumed by `MainWindow.xaml`'s Settings section.

- [ ] **Step 1: Write BenchmarkViewModel**

`src/ApriConverter.App/ViewModels/BenchmarkViewModel.cs`:
```csharp
using System.Collections.ObjectModel;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApriConverter.App.ViewModels;

public partial class BenchmarkViewModel : ObservableObject
{
    private readonly IHardwareBenchmarkService _benchmarkService;
    private readonly SettingsViewModel _settingsViewModel;

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private int _recommendedConcurrency;
    [ObservableProperty] private bool _hasResults;

    public ObservableCollection<BenchmarkResult> Results { get; } = new();

    public BenchmarkViewModel(IHardwareBenchmarkService benchmarkService, SettingsViewModel settingsViewModel)
    {
        _benchmarkService = benchmarkService;
        _settingsViewModel = settingsViewModel;
    }

    [RelayCommand]
    private async Task RunAsync()
    {
        IsRunning = true;
        HasResults = false;
        Results.Clear();
        try
        {
            var progress = new Progress<string>(status => StatusText = status);
            var report = await _benchmarkService.RunAsync(progress);
            foreach (var result in report.Results)
                Results.Add(result);
            RecommendedConcurrency = report.RecommendedConcurrency;
            HasResults = true;
            StatusText = "Готово";
        }
        catch (Exception ex)
        {
            StatusText = $"Не удалось выполнить проверку: {ex.Message}";
        }
        finally
        {
            IsRunning = false;
        }
    }

    [RelayCommand]
    private void ApplyRecommendation()
    {
        _settingsViewModel.SimultaneousConversions = RecommendedConcurrency;
    }
}
```

- [ ] **Step 2: Do NOT register BenchmarkViewModel in DI — construct it manually inside MainViewModel**

`BenchmarkViewModel` depends on `SettingsViewModel`, and `SettingsViewModel` is deliberately **not** a DI-registered service — Task 12 has `MainViewModel` construct it manually (`Settings = new SettingsViewModel(settingsStore, this);`) because `SettingsViewModel` needs a back-reference to the `MainViewModel` that's constructing it, which DI's automatic constructor injection can't express. `BenchmarkViewModel` has the exact same problem one level removed: if it were DI-registered with `SettingsViewModel` as a constructor parameter, the container would have nothing to inject (no `SettingsViewModel` registration exists to satisfy it), and resolution would throw at startup.

The fix is the same pattern Task 12 already uses: `MainViewModel` constructs `BenchmarkViewModel` manually too, right after it constructs `Settings`. This task does **not** add any `services.AddSingleton<BenchmarkViewModel>();` line anywhere — skip that step entirely.

- [ ] **Step 3: Add MainViewModel property, take IHardwareBenchmarkService as a constructor parameter, and construct Benchmark manually**

In `src/ApriConverter.App/ViewModels/MainViewModel.cs`, add a `Benchmark` property (no setter — assigned once in the constructor, like `Settings`):
```csharp
    public BenchmarkViewModel Benchmark { get; }
```
Add `IHardwareBenchmarkService benchmarkService` as a new constructor parameter (after `HistoryViewModel history`, before `ISettingsStore settingsStore` — `IHardwareBenchmarkService` **is** a normal DI-registered service, from Task 13, so this parameter resolves automatically). Add `using ApriConverter.Core.Abstractions;` to the file if `IHardwareBenchmarkService` isn't already resolvable through an existing using.

At the end of the constructor, right after the existing line `Settings = new SettingsViewModel(settingsStore, this);`, add:
```csharp
        Benchmark = new BenchmarkViewModel(benchmarkService, Settings);
```
No `App.xaml.cs` changes are needed for `MainViewModel`'s own registration (`services.AddSingleton<MainViewModel>();` already resolves its constructor parameters automatically via DI, and `IHardwareBenchmarkService` is already registered from Task 13) — only the constructor signature and body above change.

- [ ] **Step 4: Add the Settings → Performance UI additions**

In `src/ApriConverter.App/MainWindow.xaml`, inside the Settings section's `PERFORMANCE` block, after the existing "Simultaneous conversions" `Grid` and its trailing `<Border Style="{StaticResource HrStyle}" Height="1" Margin="0,0,0,16"/>`, insert:
```xml
                        <Grid Margin="0,0,0,12">
                            <Grid.ColumnDefinitions>
                                <ColumnDefinition Width="*"/>
                                <ColumnDefinition Width="Auto"/>
                            </Grid.ColumnDefinitions>
                            <StackPanel>
                                <TextBlock Text="Приоритет процесса кодирования" FontWeight="SemiBold" FontSize="14" Foreground="{DynamicResource OnSurfaceBrush}"/>
                                <TextBlock Text="Ниже приоритет — меньше тормозит остальные программы" Style="{StaticResource BodyMutedStyle}" FontSize="12.5"/>
                            </StackPanel>
                            <Border Grid.Column="1" Style="{StaticResource SegContainerStyle}" VerticalAlignment="Center">
                                <StackPanel Orientation="Horizontal">
                                    <RadioButton Content="Низкий" GroupName="priority" Style="{StaticResource SegOptionFirstStyle}" IsChecked="{Binding Settings.ProcessPriority, Converter={StaticResource StringEqualsConverter}, ConverterParameter=BelowNormal}"/>
                                    <RadioButton Content="Обычный" GroupName="priority" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Settings.ProcessPriority, Converter={StaticResource StringEqualsConverter}, ConverterParameter=Normal}"/>
                                    <RadioButton Content="Высокий" GroupName="priority" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Settings.ProcessPriority, Converter={StaticResource StringEqualsConverter}, ConverterParameter=AboveNormal}"/>
                                </StackPanel>
                            </Border>
                        </Grid>
                        <Grid Margin="0,0,0,16">
                            <Grid.ColumnDefinitions>
                                <ColumnDefinition Width="*"/>
                                <ColumnDefinition Width="Auto"/>
                            </Grid.ColumnDefinitions>
                            <StackPanel>
                                <TextBlock Text="Лимит CPU-потоков на задание" FontWeight="SemiBold" FontSize="14" Foreground="{DynamicResource OnSurfaceBrush}"/>
                                <TextBlock Text="Авто — ffmpeg сам выберет оптимальное число" Style="{StaticResource BodyMutedStyle}" FontSize="12.5"/>
                            </StackPanel>
                            <Border Grid.Column="1" Style="{StaticResource SegContainerStyle}" VerticalAlignment="Center">
                                <StackPanel Orientation="Horizontal">
                                    <RadioButton Content="Авто" GroupName="threads" Style="{StaticResource SegOptionFirstStyle}" IsChecked="{Binding Settings.MaxCpuThreads, Converter={StaticResource NullableIntEqualsConverter}, ConverterParameter=0}"/>
                                    <RadioButton Content="2" GroupName="threads" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Settings.MaxCpuThreads, Converter={StaticResource NullableIntEqualsConverter}, ConverterParameter=2}"/>
                                    <RadioButton Content="4" GroupName="threads" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Settings.MaxCpuThreads, Converter={StaticResource NullableIntEqualsConverter}, ConverterParameter=4}"/>
                                    <RadioButton Content="8" GroupName="threads" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Settings.MaxCpuThreads, Converter={StaticResource NullableIntEqualsConverter}, ConverterParameter=8}"/>
                                </StackPanel>
                            </Border>
                        </Grid>
                        <Border Style="{StaticResource HrStyle}" Margin="0,0,0,16"/>

                        <TextBlock Text="Предпочитаемое ускорение" Style="{StaticResource FieldLabelStyle}"/>
                        <Border Style="{StaticResource SegContainerStyle}" HorizontalAlignment="Left" Margin="0,0,0,16">
                            <StackPanel Orientation="Horizontal">
                                <RadioButton Content="Авто" GroupName="hwaccel" Style="{StaticResource SegOptionFirstStyle}" IsChecked="{Binding Settings.PreferredHardwareAccel, Converter={StaticResource StringEqualsConverter}, ConverterParameter=Auto}"/>
                                <RadioButton Content="NVENC" GroupName="hwaccel" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Settings.PreferredHardwareAccel, Converter={StaticResource StringEqualsConverter}, ConverterParameter=Nvenc}"/>
                                <RadioButton Content="QuickSync" GroupName="hwaccel" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Settings.PreferredHardwareAccel, Converter={StaticResource StringEqualsConverter}, ConverterParameter=QuickSync}"/>
                                <RadioButton Content="AMF" GroupName="hwaccel" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Settings.PreferredHardwareAccel, Converter={StaticResource StringEqualsConverter}, ConverterParameter=Amf}"/>
                                <RadioButton Content="Нет" GroupName="hwaccel" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Settings.PreferredHardwareAccel, Converter={StaticResource StringEqualsConverter}, ConverterParameter=None}"/>
                            </StackPanel>
                        </Border>

                        <TextBlock Text="Проверка производительности" Style="{StaticResource H6Style}" Margin="0,4,0,12"/>
                        <Button Content="Проверить производительность" Style="{StaticResource BtnSecondaryStyle}" HorizontalAlignment="Left"
                                Command="{Binding Benchmark.RunCommand}" IsEnabled="{Binding Benchmark.IsRunning, Converter={StaticResource InverseBoolConverter}}"/>
                        <TextBlock Text="{Binding Benchmark.StatusText}" Style="{StaticResource BodyMutedStyle}" FontSize="12.5" Margin="0,8,0,0"
                                   Visibility="{Binding Benchmark.IsRunning, Converter={StaticResource BoolToVisibilityConverter}}"/>
                        <ItemsControl ItemsSource="{Binding Benchmark.Results}" Margin="0,8,0,0"
                                      Visibility="{Binding Benchmark.HasResults, Converter={StaticResource BoolToVisibilityConverter}}">
                            <ItemsControl.ItemTemplate>
                                <DataTemplate DataType="{x:Type sysModels:BenchmarkResult}">
                                    <Grid Margin="0,4,0,4">
                                        <Grid.ColumnDefinitions>
                                            <ColumnDefinition Width="*"/>
                                            <ColumnDefinition Width="Auto"/>
                                        </Grid.ColumnDefinitions>
                                        <TextBlock Text="{Binding EncoderLabel}" FontSize="13" Foreground="{DynamicResource OnSurfaceBrush}"/>
                                        <TextBlock Grid.Column="1" Text="{Binding RealtimeMultiplier, StringFormat='{}{0:F1}x realtime'}" FontFamily="{DynamicResource BodyFontFamily}" FontSize="13" Foreground="{DynamicResource AccentBrush}"/>
                                    </Grid>
                                </DataTemplate>
                            </ItemsControl.ItemTemplate>
                        </ItemsControl>
                        <Grid Margin="0,8,0,16" Visibility="{Binding Benchmark.HasResults, Converter={StaticResource BoolToVisibilityConverter}}">
                            <Grid.ColumnDefinitions>
                                <ColumnDefinition Width="*"/>
                                <ColumnDefinition Width="Auto"/>
                            </Grid.ColumnDefinitions>
                            <TextBlock VerticalAlignment="Center" FontSize="13" Foreground="{DynamicResource OnSurfaceBrush}">
                                <Run Text="Рекомендация: "/>
                                <Run Text="{Binding Benchmark.RecommendedConcurrency, Mode=OneWay}" FontWeight="Bold"/>
                                <Run Text=" одновременных конвертаций"/>
                            </TextBlock>
                            <Button Grid.Column="1" Content="Применить" Style="{StaticResource BtnSecondaryStyle}" Command="{Binding Benchmark.ApplyRecommendationCommand}"/>
                        </Grid>
```
Add the XML namespace `xmlns:sysModels="clr-namespace:ApriConverter.Core.Models;assembly=ApriConverter.Core"` to the `<Window ...>` root element's attribute list (alongside the existing `xmlns:vm`/`xmlns:res` declarations), since `BenchmarkResult` lives in `ApriConverter.Core.Models`, a different assembly than the App project's own `vm:` namespace.

Two new converters are referenced above that don't exist yet: `NullableIntEqualsConverter` (for the "Auto"/2/4/8 thread-limit segmented control, which binds to `int?`) — create it now as part of this task:

`src/ApriConverter.App/Converters/NullableIntEqualsConverter.cs`:
```csharp
using System.Globalization;
using System.Windows.Data;

namespace ApriConverter.App.Converters;

/// <summary>Like IntEqualsConverter, but for int? properties where the parameter "0" means
/// null ("Auto" / unlimited) rather than the literal integer zero.</summary>
public sealed class NullableIntEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (parameter is not string paramText || !int.TryParse(paramText, out var paramValue)) return false;
        var current = value as int?;
        return paramValue == 0 ? current is null : current == paramValue;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not true || parameter is not string paramText || !int.TryParse(paramText, out var paramValue))
            return Binding.DoNothing;
        return paramValue == 0 ? (int?)null : paramValue;
    }
}
```
Register it in `src/ApriConverter.App/Themes/Controls.xaml` alongside the other converters:
```xml
    <conv:NullableIntEqualsConverter x:Key="NullableIntEqualsConverter"/>
```

- [ ] **Step 5: Fix every test that constructs `MainViewModel` directly**

Adding the `Benchmark` constructor parameter in Step 3 breaks every test that constructs `MainViewModel` with the old 7-argument shape. Two files do this:
- `tests/ApriConverter.Tests/MainViewModelTests.cs` — its `MakeViewModel` helper.
- `tests/ApriConverter.Tests/SettingsViewModelTests.cs` — its `Make()` helper (Task 12).

In both files, add a minimal file-scoped fake so a `BenchmarkViewModel` can be constructed without touching real FFmpeg:
```csharp
file sealed class ThrowingHardwareBenchmarkService : IHardwareBenchmarkService
{
    public Task<BenchmarkReport> RunAsync(IProgress<string> statusProgress, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Not exercised in this test file");
}
```
(Add `using ApriConverter.Core.Abstractions;` and `using ApriConverter.Core.Models;` to each file if not already present — both are likely already imported since these files already reference other Core abstractions/models.)

Then, in each file's helper method that builds a `MainViewModel`, construct a `BenchmarkViewModel` and pass it as the new argument in the correct constructor position (after `history`, before `settingsStore`/`store` — match Step 3's parameter order exactly):
```csharp
var benchmark = new BenchmarkViewModel(new ThrowingHardwareBenchmarkService(), /* settingsViewModel placeholder — see note below */ null!);
```
Note: `BenchmarkViewModel`'s constructor also takes a `SettingsViewModel`, which doesn't exist until *after* `MainViewModel` is constructed (Task 12's design has `MainViewModel` build its own `SettingsViewModel` internally). Since these tests never call `Benchmark.ApplyRecommendationCommand` (the only place `BenchmarkViewModel` touches its `SettingsViewModel` reference), passing `null!` for that argument in test setup is safe and deliberate — document this with a one-line comment at the `null!` call site: `// SettingsViewModel isn't needed unless ApplyRecommendationCommand runs, which these tests don't exercise.`

- [ ] **Step 6: Build to verify the XAML parses and the full suite compiles and passes**

Run: `dotnet build` then `dotnet test`
Expected: 0 build errors, full suite passes.

- [ ] **Step 7: Commit**

```bash
git add src/ApriConverter.App/ViewModels/BenchmarkViewModel.cs src/ApriConverter.App/ViewModels/MainViewModel.cs src/ApriConverter.App/MainWindow.xaml src/ApriConverter.App/Converters/NullableIntEqualsConverter.cs src/ApriConverter.App/Themes/Controls.xaml tests/ApriConverter.Tests/MainViewModelTests.cs tests/ApriConverter.Tests/SettingsViewModelTests.cs
git commit -m "feat(app): add benchmark UI and remaining performance settings rows"
```

---

### Task 15: MainWindow.xaml — target-size dialog UI and command-binding fixes

**Files:**
- Modify: `src/ApriConverter.App/MainWindow.xaml`

**Interfaces:**
- Consumes: `OutputSettingsViewModel.TargetSizeMode/TargetSizeMb` (Task 11), `QueueViewModel.StartQueueCommand/PauseAllCommand` (Task 10, renamed/added).

- [ ] **Step 1: Fix the renamed/new command bindings**

In `src/ApriConverter.App/MainWindow.xaml`:
- Find `Command="{Binding Queue.StartNextCommand}"` (on the "Convert all" button) and change it to `Command="{Binding Queue.StartQueueCommand}"`.
- Find the "Pause all" button's binding, currently:
  ```xml
  <Button Content="Pause all" Style="{StaticResource BtnSecondaryStyle}" Foreground="{DynamicResource Neutral100Brush}" BorderBrush="{DynamicResource Neutral600Brush}" Margin="0,0,10,0"
          Command="{Binding Queue.PauseJobCommand}" CommandParameter="{Binding Queue.Items[0].JobId}"/>
  ```
  Replace with:
  ```xml
  <Button Content="Pause all" Style="{StaticResource BtnSecondaryStyle}" Foreground="{DynamicResource Neutral100Brush}" BorderBrush="{DynamicResource Neutral600Brush}" Margin="0,0,10,0"
          Command="{Binding Queue.PauseAllCommand}"/>
  ```

- [ ] **Step 2: Add the target-size UI to the Output Settings dialog**

The current dialog has no bitrate control at all — bitrate comes entirely from the selected preset card (Phase 1 design). This task adds the first user-facing bitrate control: a mode switch plus, in target-size mode, a target-MB field with a live-calculated-bitrate readout; in bitrate mode, it just shows the current (preset-derived) bitrate as read-only text so the number is visible before adding a real slider is warranted (a future task, not in this plan's scope).

In `src/ApriConverter.App/MainWindow.xaml`, find the "Output format" segmented control's closing `</Border>` (the one right after the four `RadioButton`s for MP4/MKV/WEBM/MOV) and the `TextBlock Text="Quality preset"` that immediately follows it. Insert the following between them:
```xml
                            <TextBlock Text="Способ задания качества" Style="{StaticResource FieldLabelStyle}"/>
                            <Border Style="{StaticResource SegContainerStyle}" HorizontalAlignment="Left" Margin="0,0,0,8">
                                <StackPanel Orientation="Horizontal">
                                    <RadioButton Content="По битрейту" GroupName="sizemode" Style="{StaticResource SegOptionFirstStyle}" IsChecked="{Binding OutputSettings.TargetSizeMode, Converter={StaticResource InverseBoolConverter}}"/>
                                    <RadioButton Content="По размеру" GroupName="sizemode" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding OutputSettings.TargetSizeMode}"/>
                                </StackPanel>
                            </Border>

                            <Grid Margin="0,0,0,16" Visibility="{Binding OutputSettings.TargetSizeMode, Converter={StaticResource InverseBoolToVisibilityConverter}}">
                                <TextBlock FontFamily="{DynamicResource BodyFontFamily}" FontSize="13" Foreground="{DynamicResource OnSurfaceBrush}">
                                    <Run Text="Битрейт видео (из пресета): "/>
                                    <Run Text="{Binding OutputSettings.VideoBitrateKbps, Mode=OneWay}"/>
                                    <Run Text=" кбит/с"/>
                                </TextBlock>
                            </Grid>
                            <Grid Margin="0,0,0,16" Visibility="{Binding OutputSettings.TargetSizeMode, Converter={StaticResource BoolToVisibilityConverter}}">
                                <StackPanel>
                                    <TextBlock Text="Целевой размер (МБ)" Style="{StaticResource FieldLabelStyle}"/>
                                    <TextBox Text="{Binding OutputSettings.TargetSizeMb, UpdateSourceTrigger=PropertyChanged}" Margin="0,0,0,4"/>
                                    <TextBlock Style="{StaticResource BodyMutedStyle}" FontSize="12">
                                        <Run Text="Расчётный битрейт видео: "/>
                                        <Run Text="{Binding OutputSettings.VideoBitrateKbps, Mode=OneWay}"/>
                                        <Run Text=" кбит/с"/>
                                    </TextBlock>
                                </StackPanel>
                            </Grid>
```

- [ ] **Step 3: Build and manually sanity-check**

Run: `dotnet build`
Expected: 0 errors.

- [ ] **Step 4: Commit**

```bash
git add src/ApriConverter.App/MainWindow.xaml
git commit -m "feat(app): add target-size compression UI and fix queue command bindings"
```

---

### Task 16: Manual end-to-end acceptance (user-run)

**Files:** none (verification only).

**Interfaces:** exercises the full Phase 2 stack.

- [ ] **Step 1: Build, test, and run**

```bash
dotnet build
dotnet test
dotnet run --project src/ApriConverter.App
```
Expected: all tests pass (some FFmpeg-dependent ones will SKIP if `tools/ffmpeg` binaries aren't present locally — that's fine, they ran for real in earlier tasks' dispatches which have the binaries).

- [ ] **Step 2: Verify parallel queue**

Add 3-4 files, go to Settings → Performance, set "Simultaneous conversions" to 2, Save. Go back to Convert, click "Convert all". Expected: two files show "Running" simultaneously in the dark progress screen; when one finishes, a third automatically starts without clicking anything.

- [ ] **Step 3: Verify target-size compression**

Add a file, open "Output settings", switch to "По размеру", enter e.g. 10 MB. Expected: the displayed calculated bitrate updates live; after converting, the output file's actual size should be close to (within a few percent of) 10 MB.

- [ ] **Step 4: Verify hardware acceleration (if this machine has a supported GPU)**

In Settings → Performance, ensure "GPU acceleration" is On and "Предпочитаемое ускорение" is "Авто". Convert a file. Expected: if this machine has NVENC/QuickSync/AMF, encoding should be noticeably faster than Phase 1's CPU-only encoding. If this machine has no such hardware, conversion should still succeed via CPU (no crash, no hang) — the detection step silently found nothing and `HardwareAccel` stayed `null`.

- [ ] **Step 5: Verify the benchmark**

Settings → Performance → "Проверить производительность". Expected: a short wait (a few seconds), then a list of tested encoders with realtime-multiplier numbers, and a recommended concurrency with an "Применить" button that updates "Simultaneous conversions".

- [ ] **Step 6: Verify expanded presets**

Open "Output settings" — the quality-preset grid should now show 12 cards (scrollable) including iPhone, Android, PlayStation 5, Xbox, TikTok, X (Twitter), LinkedIn alongside the original 5.

- [ ] **Step 7: Report back**

Note anything that looks or behaves wrong — particularly around the parallel queue (race conditions are the highest-risk area of this phase) and hardware-acceleration fallback behavior if a hardware encode fails partway through.
