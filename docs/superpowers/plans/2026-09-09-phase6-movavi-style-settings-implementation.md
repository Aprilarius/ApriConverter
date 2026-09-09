# Phase 6 (Movavi-style Settings Functionality) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Bring three specific functionality gaps up to Movavi/Wondershare's level, without touching the app's own visual design system: preset categories with icon tabs, a per-file thumbnail + per-file format picker in the Convert queue, and a simple Low/Medium/High/Original quality slider layered over the existing exact-kbps slider (hidden behind "Расширенные настройки").

**Architecture:** Pure additive layer on top of the existing, already-working pipeline (`IJobDefaultsSource`, `QueueViewModel`, `FFmpegArgumentBuilder`, `SizeEstimator`) — no changes to how jobs are actually encoded, only to how their settings are chosen. `Preset` gains a `Category` field; `OutputSettingsViewModel` gains preset-tab filtering and a job-scoped "open this dialog for one specific job" mode (reusing `QueueViewModel.SetJobEncoding`, already built in Phase 4); `OutputSettingsViewModel`/`CompressionSettingsViewModel`/`EditViewModel` each gain the same `SelectedQualityLevel` enum property, applied via the same reentrancy-guarded pattern their existing `RecalculateEstimate`/`RecalculateEstimatedSize` methods already use; `QueueViewModel` gains an optional `IThumbnailService` for per-row thumbnails.

**Tech Stack:** C#/.NET 8, WPF, CommunityToolkit.Mvvm, xUnit + FluentAssertions.

**Spec:** docs/superpowers/specs/2026-09-09-phase6-movavi-style-settings-design.md

## Global Constraints

- No new container/codec/resolution options — work only with the existing `ContainerFormat`/`VideoCodec`/`AudioCodec` enums (spec §4).
- The Compress section (Фаза 5) gets the simple quality slider but NOT a format picker or editing tools — that boundary from Фаза 5 stays (spec §2.1, §4).
- Fixed bitrates: Low = 1500/96 (video/audio kbps), Medium = 4000/128 (matches today's defaults — selecting Medium must not change current out-of-the-box behavior), High = 8000/192, Original = source's own bitrate (from `MediaFile.BitrateBps`, converted to kbps)/192 audio fallback (spec §3.3).
- The quality-level segmented control never shows a 5th "Custom" button — Custom is reached only by manually touching the exact-kbps slider, the target-size fields, or switching bitrate/size mode; when the state is Custom, all 4 segment buttons appear unchecked (spec §3.3).
- Every existing test must keep passing unmodified unless a task's own brief says otherwise.

---

### Task 1: Core model changes — `PresetCategory`, `Preset.Category`, `QualityLevel`

**Files:**
- Modify: `src/ApriConverter.Core/Models/Preset.cs`
- Modify: `src/ApriConverter.Core/BuiltInPresets.cs`
- Create: `src/ApriConverter.Core/Models/QualityLevel.cs`
- Test: `tests/ApriConverter.Tests/BuiltInPresetsTests.cs` (new file — no such test file exists yet; confirm with `ls tests/ApriConverter.Tests/BuiltInPresetsTests.cs` before creating, in case a later task already added one)

**Interfaces:**
- Produces: `ApriConverter.Core.Models.PresetCategory` (enum: `Quality`, `Device`, `Social`), `Preset.Category` (required `PresetCategory` property), `ApriConverter.Core.Models.QualityLevel` (enum: `Low`, `Medium`, `High`, `Original`, `Custom`).

- [ ] **Step 1: Write the failing test**

```csharp
using ApriConverter.Core;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class BuiltInPresetsTests
{
    [Theory]
    [InlineData("Минимальный размер", PresetCategory.Quality)]
    [InlineData("Максимальное качество", PresetCategory.Quality)]
    [InlineData("iPhone", PresetCategory.Device)]
    [InlineData("Android", PresetCategory.Device)]
    [InlineData("PlayStation 5", PresetCategory.Device)]
    [InlineData("Xbox", PresetCategory.Device)]
    [InlineData("YouTube 1080p", PresetCategory.Social)]
    [InlineData("WhatsApp", PresetCategory.Social)]
    [InlineData("Instagram Reels", PresetCategory.Social)]
    [InlineData("TikTok", PresetCategory.Social)]
    [InlineData("X (Twitter)", PresetCategory.Social)]
    [InlineData("LinkedIn", PresetCategory.Social)]
    public void EachBuiltInPreset_HasExpectedCategory(string presetName, PresetCategory expectedCategory)
    {
        var preset = BuiltInPresets.All.Single(p => p.Name == presetName);

        preset.Category.Should().Be(expectedCategory);
    }

    [Fact]
    public void All_HasExactlyTwelvePresets()
    {
        BuiltInPresets.All.Should().HaveCount(12);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test --filter "FullyQualifiedName~BuiltInPresetsTests"`
Expected: compile error — `Preset.Category`/`PresetCategory` do not exist.

- [ ] **Step 3: Create `QualityLevel`**

```csharp
namespace ApriConverter.Core.Models;

/// <summary>The simple quality control (Movavi/Wondershare-style: a Low/Medium/High/Original
/// segmented choice instead of a raw kbps slider). Custom means the user has manually touched
/// the exact-kbps slider, the target-size fields, or the bitrate/size mode switch — it is never
/// picked directly, only arrived at.</summary>
public enum QualityLevel { Low, Medium, High, Original, Custom }
```

- [ ] **Step 4: Add `Category` to `Preset`**

In `src/ApriConverter.Core/Models/Preset.cs`, add a namespace-qualified enum and the new field:

```csharp
namespace ApriConverter.Core.Models;

public enum PresetCategory { Quality, Device, Social }

public sealed record Preset
{
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required PresetCategory Category { get; init; }
    public required EncodingSettings Settings { get; init; }
}
```

- [ ] **Step 5: Add `Category = ...` to every preset in `BuiltInPresets.cs`**

Add `Category = PresetCategory.Quality,` / `.Device,` / `.Social,` as the second line inside each of the 12 `new Preset { ... }` object initializers (right after `Name = "..."`), matching the table in Step 1's test exactly:

```csharp
new Preset
{
    Name = "YouTube 1080p",
    Category = PresetCategory.Social,
    Description = "H.264, 1920×1080, 8000 кбит/с видео, AAC 192 кбит/с",
    Settings = new EncodingSettings { ... }
},
```

Repeat for all 12 — `PresetCategory.Quality` for "Минимальный размер"/"Максимальное качество", `PresetCategory.Device` for "iPhone"/"Android"/"PlayStation 5"/"Xbox", `PresetCategory.Social` for the remaining six ("YouTube 1080p", "WhatsApp", "Instagram Reels", "TikTok", "X (Twitter)", "LinkedIn"). Do not change any `Settings = ...` block — only add the new `Category` line to each.

- [ ] **Step 6: Run tests to verify they pass**

Run: `dotnet test --filter "FullyQualifiedName~BuiltInPresetsTests"`
Expected: PASS, all 13 cases green.

- [ ] **Step 7: Run the full suite to confirm nothing else broke**

Run: `dotnet test`
Expected: same total as before this task plus these new tests — `Preset` is a `required`-field record, so ANY other code constructing a `Preset` object initializer without `Category` will now fail to compile; grep the whole repo for `new Preset` to confirm `BuiltInPresets.cs` is the only place one is constructed:
`grep -rn "new Preset" src/ tests/`
If any other call site exists, add a `Category = PresetCategory.Quality` (or whichever fits) to it before running the suite.

- [ ] **Step 8: Commit**

```bash
git add src/ApriConverter.Core/Models/Preset.cs src/ApriConverter.Core/Models/QualityLevel.cs src/ApriConverter.Core/BuiltInPresets.cs tests/ApriConverter.Tests/BuiltInPresetsTests.cs
git commit -m "feat(core): add PresetCategory (Quality/Device/Social) and QualityLevel enums"
```

---

### Task 2: Preset category filtering + per-job "open this dialog for one file" mode

**Files:**
- Modify: `src/ApriConverter.App/ViewModels/OutputSettingsViewModel.cs`
- Modify: `src/ApriConverter.App/ViewModels/MainViewModel.cs`
- Test: `tests/ApriConverter.Tests/OutputSettingsViewModelTests.cs`
- Test: `tests/ApriConverter.Tests/MainViewModelTests.cs`

**Interfaces:**
- Consumes: `PresetCategory`/`Preset.Category` (Task 1), `QueueViewModel.GetJob(Guid)` / `QueueViewModel.SetJobEncoding(Guid, EncodingSettings)` (both already exist, unchanged).
- Produces: `OutputSettingsViewModel.SelectedPresetCategory` (`PresetCategory`, default `PresetCategory.Quality`), `OutputSettingsViewModel.FilteredPresets` (`IEnumerable<Preset>`, computed), `OutputSettingsViewModel.OpenDialogForJob(Guid jobId, EncodingSettings currentEncoding)`, `OutputSettingsViewModel.JobEncodingRequested` (`event EventHandler<JobEncodingRequestedEventArgs>?`), `MainViewModel.OpenJobFormatDialogCommand` (`[RelayCommand] private void OpenJobFormatDialog(Guid jobId)`).

- [ ] **Step 1: Write the failing tests**

Add to `tests/ApriConverter.Tests/OutputSettingsViewModelTests.cs`:

```csharp
[Fact]
public void FilteredPresets_DefaultsToQualityCategory()
{
    var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());

    vm.FilteredPresets.Should().OnlyContain(p => p.Category == PresetCategory.Quality);
    vm.FilteredPresets.Should().HaveCount(2);
}

[Theory]
[InlineData(PresetCategory.Quality, 2)]
[InlineData(PresetCategory.Device, 4)]
[InlineData(PresetCategory.Social, 6)]
public void FilteredPresets_ChangingCategory_FiltersToThatCategoryOnly(PresetCategory category, int expectedCount)
{
    var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());

    vm.SelectedPresetCategory = category;

    vm.FilteredPresets.Should().OnlyContain(p => p.Category == category);
    vm.FilteredPresets.Should().HaveCount(expectedCount);
}

[Fact]
public void OpenDialogForJob_SeedsDialogFieldsFromThePassedInEncoding_NotFromGlobalDefaults()
{
    var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
    {
        Container = ContainerFormat.Mp4,
        VideoBitrateKbps = 4000
    };
    var jobEncoding = new EncodingSettings { Container = ContainerFormat.Mkv, VideoCodec = VideoCodec.H265, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 9000, AudioBitrateKbps = 192 };

    vm.OpenDialogForJob(Guid.NewGuid(), jobEncoding);

    vm.IsDialogOpen.Should().BeTrue();
    vm.Container.Should().Be(ContainerFormat.Mkv);
    vm.VideoCodec.Should().Be(VideoCodec.H265);
    vm.VideoBitrateKbps.Should().Be(9000);
}

[Fact]
public void ApplyDialog_AfterOpenDialogForJob_RaisesJobEncodingRequestedInsteadOfChangingGlobalDefaults()
{
    var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
    {
        Container = ContainerFormat.Mp4,
        VideoBitrateKbps = 4000
    };
    var jobId = Guid.NewGuid();
    (Guid JobId, EncodingSettings Encoding)? raised = null;
    vm.JobEncodingRequested += (_, e) => raised = (e.JobId, e.Encoding);
    vm.OpenDialogForJob(jobId, new EncodingSettings { Container = ContainerFormat.WebM, VideoCodec = VideoCodec.Vp9, AudioCodec = AudioCodec.Opus, VideoBitrateKbps = 3000, AudioBitrateKbps = 128 });

    vm.ApplyDialogCommand.Execute(null);

    raised.Should().NotBeNull();
    raised!.Value.JobId.Should().Be(jobId);
    raised.Value.Encoding.Container.Should().Be(ContainerFormat.WebM);
    vm.Container.Should().Be(ContainerFormat.Mp4, "opening the dialog for a job must never change the global default the next NEW file will use");
    vm.VideoBitrateKbps.Should().Be(4000);
}

[Fact]
public void CancelDialog_AfterOpenDialogForJob_DoesNotRaiseJobEncodingRequested()
{
    var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());
    var raised = false;
    vm.JobEncodingRequested += (_, _) => raised = true;
    vm.OpenDialogForJob(Guid.NewGuid(), new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 });

    vm.CancelDialogCommand.Execute(null);

    raised.Should().BeFalse();
}

[Fact]
public void ApplyDialog_WithoutOpenDialogForJob_DoesNotRaiseJobEncodingRequested()
{
    // The normal, existing top-level "Output settings" button flow (global defaults) must be
    // completely unaffected by this feature.
    var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());
    var raised = false;
    vm.JobEncodingRequested += (_, _) => raised = true;
    vm.OpenDialogCommand.Execute(null);

    vm.ApplyDialogCommand.Execute(null);

    raised.Should().BeFalse();
}
```

Add to `tests/ApriConverter.Tests/MainViewModelTests.cs` (inside the existing test class, using its `MakeViewModel` helper):

```csharp
[Fact]
public void OpenJobFormatDialogCommand_ExistingJob_OpensDialogSeededFromThatJobsEncoding()
{
    var mainViewModel = MakeViewModel(out _, out _);
    mainViewModel.Queue.AddFileCommand.Execute("C:\\video.mp4");
    var jobId = mainViewModel.Queue.Items[0].JobId;

    mainViewModel.OpenJobFormatDialogCommand.Execute(jobId);

    mainViewModel.OutputSettings.IsDialogOpen.Should().BeTrue();
}

[Fact]
public void JobEncodingRequested_ForwardedToQueueSetJobEncoding()
{
    var mainViewModel = MakeViewModel(out _, out _);
    mainViewModel.Queue.AddFileCommand.Execute("C:\\video.mp4");
    var jobId = mainViewModel.Queue.Items[0].JobId;
    mainViewModel.OpenJobFormatDialogCommand.Execute(jobId);
    mainViewModel.OutputSettings.VideoBitrateKbps = 12000;

    mainViewModel.OutputSettings.ApplyDialogCommand.Execute(null);

    mainViewModel.Queue.GetJob(jobId)!.Encoding.VideoBitrateKbps.Should().Be(12000);
}
```

(If `MakeViewModel`'s signature in that file differs slightly from `MakeViewModel(out _, out _)`, check the file first and call it exactly the way the file's own existing tests do — do not guess a different overload.)

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test --filter "FullyQualifiedName~OutputSettingsViewModelTests|FullyQualifiedName~MainViewModelTests"`
Expected: compile errors — `FilteredPresets`/`SelectedPresetCategory`/`OpenDialogForJob`/`JobEncodingRequested`/`OpenJobFormatDialogCommand` don't exist yet.

- [ ] **Step 3: Implement in `OutputSettingsViewModel`**

Read the current file first (Task 1 already changed `Preset` to require `Category`, so this file must already compile against that). Add:

```csharp
public sealed class JobEncodingRequestedEventArgs : EventArgs
{
    public required Guid JobId { get; init; }
    public required EncodingSettings Encoding { get; init; }
}
```
(as a top-level class in the same file, or its own file under `ViewModels` — either is fine, keep it next to `OutputSettingsViewModel` since nothing else uses it.)

Add the new observable property and computed filter, near `SelectedPreset`:
```csharp
[ObservableProperty] private PresetCategory _selectedPresetCategory = PresetCategory.Quality;

public IEnumerable<Preset> FilteredPresets => Presets.Where(p => p.Category == SelectedPresetCategory);

partial void OnSelectedPresetCategoryChanged(PresetCategory value) => OnPropertyChanged(nameof(FilteredPresets));
```
(`using System.Linq;` — this project has `ImplicitUsings` enabled per its `.csproj`, so this should already be available without an explicit `using`; confirm by checking the top of the file — if other LINQ calls already appear unqualified elsewhere in this file or its neighbors, no import is needed.)

Add the job-targeting field, method, and event:
```csharp
/// <summary>Set by OpenDialogForJob, cleared whenever the dialog closes (Apply or Cancel) —
/// while set, ApplyDialog raises JobEncodingRequested for this one job instead of leaving the
/// applied values as the new global default for files added later.</summary>
private Guid? _targetJobId;

public event EventHandler<JobEncodingRequestedEventArgs>? JobEncodingRequested;

/// <summary>Opens the Output settings dialog seeded from ONE job's own current encoding
/// (rather than the global defaults) — backs the Convert queue row's clickable format tag.</summary>
public void OpenDialogForJob(Guid jobId, EncodingSettings currentEncoding)
{
    _dialogSnapshot = new DialogSnapshot(SelectedPreset, Container, VideoCodec, AudioCodec, Width, Height, Fps, OutputFolder,
        TargetSizeMode, TargetSizeMb, VideoBitrateKbps, AudioBitrateKbps);
    _targetJobId = jobId;
    Container = currentEncoding.Container;
    VideoCodec = currentEncoding.VideoCodec;
    AudioCodec = currentEncoding.AudioCodec;
    Width = currentEncoding.Width;
    Height = currentEncoding.Height;
    Fps = currentEncoding.Fps;
    VideoBitrateKbps = currentEncoding.VideoBitrateKbps;
    AudioBitrateKbps = currentEncoding.AudioBitrateKbps;
    IsDialogOpen = true;
}
```

Change `ApplyDialog()` from:
```csharp
[RelayCommand]
private void ApplyDialog()
{
    _dialogSnapshot = null;
    IsDialogOpen = false;
}
```
to:
```csharp
[RelayCommand]
private void ApplyDialog()
{
    if (_targetJobId is Guid jobId)
    {
        JobEncodingRequested?.Invoke(this, new JobEncodingRequestedEventArgs { JobId = jobId, Encoding = ToEncodingSettings() });
        // Restore the snapshot so this job-scoped edit never leaks into the global defaults the
        // NEXT newly-added file would otherwise pick up.
        if (_dialogSnapshot is DialogSnapshot snapshot)
        {
            SelectedPreset = snapshot.SelectedPreset;
            Container = snapshot.Container;
            VideoCodec = snapshot.VideoCodec;
            AudioCodec = snapshot.AudioCodec;
            Width = snapshot.Width;
            Height = snapshot.Height;
            Fps = snapshot.Fps;
            OutputFolder = snapshot.OutputFolder;
            TargetSizeMode = snapshot.TargetSizeMode;
            TargetSizeMb = snapshot.TargetSizeMb;
            AudioBitrateKbps = snapshot.AudioBitrateKbps;
            VideoBitrateKbps = snapshot.VideoBitrateKbps;
        }
        _targetJobId = null;
    }
    _dialogSnapshot = null;
    IsDialogOpen = false;
}
```

Change `CancelDialog()` to also clear `_targetJobId` (it already restores the snapshot for the normal Cancel flow, which is exactly correct for the job-scoped case too — no other change needed there beyond clearing the field):
```csharp
[RelayCommand]
private void CancelDialog()
{
    if (_dialogSnapshot is DialogSnapshot snapshot)
    {
        SelectedPreset = snapshot.SelectedPreset;
        Container = snapshot.Container;
        VideoCodec = snapshot.VideoCodec;
        AudioCodec = snapshot.AudioCodec;
        Width = snapshot.Width;
        Height = snapshot.Height;
        Fps = snapshot.Fps;
        OutputFolder = snapshot.OutputFolder;
        TargetSizeMode = snapshot.TargetSizeMode;
        TargetSizeMb = snapshot.TargetSizeMb;
        AudioBitrateKbps = snapshot.AudioBitrateKbps;
        VideoBitrateKbps = snapshot.VideoBitrateKbps;
        _dialogSnapshot = null;
    }
    _targetJobId = null;
    IsDialogOpen = false;
}
```

- [ ] **Step 4: Wire `MainViewModel`**

In the constructor, after `CompressionSettings.OutputFolder = OutputSettings.OutputFolder;`, add:
```csharp
OutputSettings.JobEncodingRequested += (_, e) => Queue.SetJobEncoding(e.JobId, e.Encoding);
```

Add a new command near `OpenEditor`:
```csharp
[RelayCommand]
private void OpenJobFormatDialog(Guid jobId)
{
    var job = Queue.GetJob(jobId);
    if (job is null) return;
    OutputSettings.OpenDialogForJob(jobId, job.Encoding);
}
```

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet test --filter "FullyQualifiedName~OutputSettingsViewModelTests|FullyQualifiedName~MainViewModelTests"`
Expected: PASS, all new cases green, no existing case broken.

- [ ] **Step 6: Run the full suite**

Run: `dotnet test`
Expected: previous total + 9, all passing.

- [ ] **Step 7: Commit**

```bash
git add src/ApriConverter.App/ViewModels/OutputSettingsViewModel.cs src/ApriConverter.App/ViewModels/MainViewModel.cs tests/ApriConverter.Tests/OutputSettingsViewModelTests.cs tests/ApriConverter.Tests/MainViewModelTests.cs
git commit -m "feat(app): preset category filtering + per-job Output settings dialog mode"
```

---

### Task 3: Simple quality-level control (`OutputSettingsViewModel`, `CompressionSettingsViewModel`, `EditViewModel`)

This is one task because it's the same shape of change applied to three files — don't split it into three dispatches.

**Files:**
- Modify: `src/ApriConverter.App/ViewModels/OutputSettingsViewModel.cs`
- Modify: `src/ApriConverter.App/ViewModels/CompressionSettingsViewModel.cs`
- Modify: `src/ApriConverter.App/ViewModels/EditViewModel.cs`
- Test: `tests/ApriConverter.Tests/OutputSettingsViewModelTests.cs`
- Test: `tests/ApriConverter.Tests/CompressionSettingsViewModelTests.cs`
- Test: `tests/ApriConverter.Tests/EditViewModelTests.cs`

**Interfaces:**
- Consumes: `QualityLevel` (Task 1).
- Produces: `SelectedQualityLevel` (`QualityLevel`) on all three classes. `OutputSettingsViewModel`/`CompressionSettingsViewModel` also gain `SourceBitrateBps` (`long`, populated in `OnFileProbed`).

- [ ] **Step 1: Write the failing tests — `OutputSettingsViewModelTests.cs`**

```csharp
[Fact]
public void SelectedQualityLevel_Medium_SetsTheCurrentDefaultBitrates()
{
    var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());

    vm.SelectedQualityLevel = QualityLevel.Medium;

    vm.VideoBitrateKbps.Should().Be(4000);
    vm.AudioBitrateKbps.Should().Be(128);
    vm.TargetSizeMode.Should().BeFalse();
}

[Theory]
[InlineData(QualityLevel.Low, 1500, 96)]
[InlineData(QualityLevel.High, 8000, 192)]
public void SelectedQualityLevel_LowOrHigh_SetsExpectedFixedBitrates(QualityLevel level, int expectedVideoKbps, int expectedAudioKbps)
{
    var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());

    vm.SelectedQualityLevel = level;

    vm.VideoBitrateKbps.Should().Be(expectedVideoKbps);
    vm.AudioBitrateKbps.Should().Be(expectedAudioKbps);
}

[Fact]
public void SelectedQualityLevel_Original_UsesSourceBitrateOnceProbed()
{
    var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());
    vm.OnFileProbed(new MediaFile
    {
        FilePath = "C:\\video.mp4", Duration = TimeSpan.FromSeconds(60), Width = 1920, Height = 1080,
        VideoCodecName = "h264", BitrateBps = 6_500_000, FileSizeBytes = 1
    });

    vm.SelectedQualityLevel = QualityLevel.Original;

    vm.VideoBitrateKbps.Should().Be(6500);
}

[Fact]
public void ManuallyChangingVideoBitrateKbps_SetsQualityLevelToCustom()
{
    var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
    {
        SelectedQualityLevel = QualityLevel.Medium
    };

    vm.VideoBitrateKbps = 3333;

    vm.SelectedQualityLevel.Should().Be(QualityLevel.Custom);
}

[Fact]
public void ManuallyEnablingTargetSizeMode_SetsQualityLevelToCustom()
{
    var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
    {
        SelectedQualityLevel = QualityLevel.High
    };

    vm.TargetSizeMode = true;

    vm.SelectedQualityLevel.Should().Be(QualityLevel.Custom);
}

[Fact]
public void SelectingLowThenHigh_DoesNotLeaveQualityLevelStuckOnCustom()
{
    // Regression guard for the reentrancy flag: applying a fixed level sets VideoBitrateKbps,
    // which must NOT itself flip SelectedQualityLevel back to Custom while the level is being applied.
    var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());

    vm.SelectedQualityLevel = QualityLevel.Low;
    vm.SelectedQualityLevel = QualityLevel.High;

    vm.SelectedQualityLevel.Should().Be(QualityLevel.High);
    vm.VideoBitrateKbps.Should().Be(8000);
}
```

- [ ] **Step 2: Write the failing tests — `CompressionSettingsViewModelTests.cs`**

```csharp
[Fact]
public void SelectedQualityLevel_Medium_SetsFixedBitrates()
{
    var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests());

    vm.SelectedQualityLevel = QualityLevel.Medium;

    vm.VideoBitrateKbps.Should().Be(4000);
    vm.AudioBitrateKbps.Should().Be(128);
    vm.TargetSizeMode.Should().BeFalse();
}

[Fact]
public void SelectedQualityLevel_Original_UsesSourceBitrateOnceProbed()
{
    var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests());
    vm.OnFileProbed(new MediaFile
    {
        FilePath = "C:\\video.mp4", Duration = TimeSpan.FromSeconds(60), Width = 1920, Height = 1080,
        VideoCodecName = "h264", BitrateBps = 5_000_000, FileSizeBytes = 1
    });

    vm.SelectedQualityLevel = QualityLevel.Original;

    vm.VideoBitrateKbps.Should().Be(5000);
}

[Fact]
public void ManuallyChangingVideoBitrateKbps_SetsQualityLevelToCustom()
{
    var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests())
    {
        SelectedQualityLevel = QualityLevel.Medium
    };

    vm.VideoBitrateKbps = 3333;

    vm.SelectedQualityLevel.Should().Be(QualityLevel.Custom);
}
```

- [ ] **Step 3: Write the failing tests — `EditViewModelTests.cs`**

```csharp
[Fact]
public void SelectedQualityLevel_Medium_SetsVideoBitrateKbpsTo4000()
{
    var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }, MakeEncoding());

    vm.SelectedQualityLevel = QualityLevel.Medium;

    vm.VideoBitrateKbps.Should().Be(4000);
}

[Fact]
public void SelectedQualityLevel_Original_UsesSourceBitrate()
{
    // MakeSource() in this file returns BitrateBps = 1000 (bps) — confirm the exact value in the
    // live helper before asserting; adjust the expected kbps below to match 1000/1000 if it
    // differs from what's assumed here.
    var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }, MakeEncoding());

    vm.SelectedQualityLevel = QualityLevel.Original;

    vm.VideoBitrateKbps.Should().Be(1); // MakeSource()'s BitrateBps=1000 -> 1000/1000 = 1 kbps; if MakeSource's BitrateBps differs, recompute this expectation as BitrateBps/1000
}

[Fact]
public void ManuallyChangingVideoBitrateKbps_SetsQualityLevelToCustom()
{
    var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }, MakeEncoding())
    {
        SelectedQualityLevel = QualityLevel.Medium
    };

    vm.VideoBitrateKbps = 3333;

    vm.SelectedQualityLevel.Should().Be(QualityLevel.Custom);
}
```

(`MakeSource()`/`MakeEncoding()` already exist as private static helpers in `EditViewModelTests.cs` from earlier phases — read the file first to confirm `MakeSource()`'s actual `BitrateBps` value and fix the `Original` test's expected kbps to match `BitrateBps / 1000` exactly, rather than guessing.)

- [ ] **Step 4: Run tests to verify they fail**

Run: `dotnet test --filter "FullyQualifiedName~SelectedQualityLevel|FullyQualifiedName~ManuallyChangingVideoBitrateKbps|FullyQualifiedName~ManuallyEnablingTargetSizeMode|FullyQualifiedName~SelectingLowThenHigh"`
Expected: compile errors — `SelectedQualityLevel` doesn't exist on any of the three classes yet.

- [ ] **Step 5: Implement in `OutputSettingsViewModel`**

Add fields/property:
```csharp
[ObservableProperty] private long _sourceBitrateBps;
[ObservableProperty] private QualityLevel _selectedQualityLevel = QualityLevel.Medium;
private bool _isApplyingQualityLevel;
```

Change `OnFileProbed` from the current one-liner:
```csharp
public void OnFileProbed(MediaFile mediaFile) => SourceDuration = mediaFile.Duration;
```
to:
```csharp
public void OnFileProbed(MediaFile mediaFile)
{
    SourceDuration = mediaFile.Duration;
    SourceBitrateBps = mediaFile.BitrateBps;
}
```

Add the level-applying handler and update the three existing partial methods that must now also flip to Custom:
```csharp
partial void OnSelectedQualityLevelChanged(QualityLevel value)
{
    if (value == QualityLevel.Custom) return;
    _isApplyingQualityLevel = true;
    try
    {
        TargetSizeMode = false;
        (VideoBitrateKbps, AudioBitrateKbps) = value switch
        {
            QualityLevel.Low => (1500, 96),
            QualityLevel.Medium => (4000, 128),
            QualityLevel.High => (8000, 192),
            QualityLevel.Original => (SourceBitrateBps > 0 ? (int)(SourceBitrateBps / 1000) : 4000, 192),
            _ => (VideoBitrateKbps, AudioBitrateKbps)
        };
    }
    finally
    {
        _isApplyingQualityLevel = false;
    }
}
```

Change:
```csharp
partial void OnVideoBitrateKbpsChanged(int value) => RecalculateEstimate();
partial void OnTargetSizeModeChanged(bool value) => RecalculateEstimate();
partial void OnTargetSizeMbChanged(int value) => RecalculateEstimate();
```
to:
```csharp
partial void OnVideoBitrateKbpsChanged(int value)
{
    RecalculateEstimate();
    if (!_isApplyingQualityLevel) SelectedQualityLevel = QualityLevel.Custom;
}
partial void OnTargetSizeModeChanged(bool value)
{
    RecalculateEstimate();
    if (!_isApplyingQualityLevel) SelectedQualityLevel = QualityLevel.Custom;
}
partial void OnTargetSizeMbChanged(int value)
{
    RecalculateEstimate();
    if (!_isApplyingQualityLevel) SelectedQualityLevel = QualityLevel.Custom;
}
```

- [ ] **Step 6: Implement in `CompressionSettingsViewModel`**

Same pattern. Add:
```csharp
[ObservableProperty] private long _sourceBitrateBps;
[ObservableProperty] private QualityLevel _selectedQualityLevel = QualityLevel.Medium;
private bool _isApplyingQualityLevel;
```

Change `OnFileProbed`:
```csharp
public void OnFileProbed(MediaFile mediaFile)
{
    LastProbedDuration = mediaFile.Duration;
    SourceBitrateBps = mediaFile.BitrateBps;
    RecalculateEstimate();
}
```

Add:
```csharp
partial void OnSelectedQualityLevelChanged(QualityLevel value)
{
    if (value == QualityLevel.Custom) return;
    _isApplyingQualityLevel = true;
    try
    {
        TargetSizeMode = false;
        (VideoBitrateKbps, AudioBitrateKbps) = value switch
        {
            QualityLevel.Low => (1500, 96),
            QualityLevel.Medium => (4000, 128),
            QualityLevel.High => (8000, 192),
            QualityLevel.Original => (SourceBitrateBps > 0 ? (int)(SourceBitrateBps / 1000) : 4000, 192),
            _ => (VideoBitrateKbps, AudioBitrateKbps)
        };
    }
    finally
    {
        _isApplyingQualityLevel = false;
    }
}
```

Change the existing partial methods the same way as Step 5:
```csharp
partial void OnVideoBitrateKbpsChanged(int value)
{
    RecalculateEstimate();
    if (!_isApplyingQualityLevel) SelectedQualityLevel = QualityLevel.Custom;
}
partial void OnTargetSizeModeChanged(bool value)
{
    RecalculateEstimate();
    if (!_isApplyingQualityLevel) SelectedQualityLevel = QualityLevel.Custom;
}
partial void OnTargetSizeMbChanged(int value)
{
    RecalculateEstimate();
    if (!_isApplyingQualityLevel) SelectedQualityLevel = QualityLevel.Custom;
}
```

- [ ] **Step 7: Implement in `EditViewModel`**

`EditViewModel` has no adjustable `AudioBitrateKbps` (audio bitrate here always comes from `_encoding.AudioBitrateKbps`, unchanged) — the quality level only ever touches `VideoBitrateKbps`. Add:
```csharp
[ObservableProperty] private QualityLevel _selectedQualityLevel = QualityLevel.Medium;
private bool _isApplyingQualityLevel;

partial void OnSelectedQualityLevelChanged(QualityLevel value)
{
    if (value == QualityLevel.Custom) return;
    _isApplyingQualityLevel = true;
    try
    {
        TargetSizeMode = false;
        VideoBitrateKbps = value switch
        {
            QualityLevel.Low => 1500,
            QualityLevel.Medium => 4000,
            QualityLevel.High => 8000,
            QualityLevel.Original => Source.BitrateBps > 0 ? (int)(Source.BitrateBps / 1000) : 4000,
            _ => VideoBitrateKbps
        };
    }
    finally
    {
        _isApplyingQualityLevel = false;
    }
}
```

Change the existing:
```csharp
partial void OnVideoBitrateKbpsChanged(int value) => RecalculateEstimatedSize();
partial void OnTargetSizeModeChanged(bool value) => RecalculateEstimatedSize();
partial void OnTargetSizeMbChanged(int value) => RecalculateEstimatedSize();
```
to:
```csharp
partial void OnVideoBitrateKbpsChanged(int value)
{
    RecalculateEstimatedSize();
    if (!_isApplyingQualityLevel) SelectedQualityLevel = QualityLevel.Custom;
}
partial void OnTargetSizeModeChanged(bool value)
{
    RecalculateEstimatedSize();
    if (!_isApplyingQualityLevel) SelectedQualityLevel = QualityLevel.Custom;
}
partial void OnTargetSizeMbChanged(int value)
{
    RecalculateEstimatedSize();
    if (!_isApplyingQualityLevel) SelectedQualityLevel = QualityLevel.Custom;
}
```

- [ ] **Step 8: Run tests to verify they pass**

Run: `dotnet test --filter "FullyQualifiedName~SelectedQualityLevel|FullyQualifiedName~ManuallyChangingVideoBitrateKbps|FullyQualifiedName~ManuallyEnablingTargetSizeMode|FullyQualifiedName~SelectingLowThenHigh"`
Expected: PASS. If the `EditViewModel` "Original" test's expected kbps doesn't match (per the note in Step 3), fix the test's literal expected value to `MakeSource().BitrateBps / 1000`, not the implementation.

- [ ] **Step 9: Run the full suite**

Run: `dotnet test`
Expected: previous total + 12, all passing.

- [ ] **Step 10: Commit**

```bash
git add src/ApriConverter.App/ViewModels/OutputSettingsViewModel.cs src/ApriConverter.App/ViewModels/CompressionSettingsViewModel.cs src/ApriConverter.App/ViewModels/EditViewModel.cs tests/ApriConverter.Tests/OutputSettingsViewModelTests.cs tests/ApriConverter.Tests/CompressionSettingsViewModelTests.cs tests/ApriConverter.Tests/EditViewModelTests.cs
git commit -m "feat(app): simple Low/Medium/High/Original quality level across Output settings, Compression section, and Compress section"
```

---

### Task 4: Per-row thumbnails

**Files:**
- Modify: `src/ApriConverter.App/ViewModels/QueueViewModel.cs`
- Modify: `src/ApriConverter.App/ViewModels/JobItemViewModel.cs`
- Modify: `src/ApriConverter.App/App.xaml.cs`
- Test: `tests/ApriConverter.Tests/QueueViewModelTests.cs`

**Interfaces:**
- Consumes: `IThumbnailService.GenerateThumbnailAsync(string, TimeSpan, string, CancellationToken)` (already exists, unchanged).
- Produces: `JobItemViewModel.ThumbnailPath` (`string?`, settable internally, bindable), `QueueViewModel`'s constructor gains one more optional trailing parameter `IThumbnailService? thumbnailService = null`.

- [ ] **Step 1: Write the failing tests**

Add to `tests/ApriConverter.Tests/QueueViewModelTests.cs`:

```csharp
file sealed class FakeThumbnailServiceForQueueTests : IThumbnailService
{
    public List<string> RequestedSourcePaths { get; } = new();
    public bool ShouldThrow { get; set; }

    public Task GenerateThumbnailAsync(string sourceFilePath, TimeSpan atTime, string outputImagePath, CancellationToken cancellationToken = default)
    {
        RequestedSourcePaths.Add(sourceFilePath);
        if (ShouldThrow) throw new InvalidOperationException("simulated thumbnail failure");
        File.WriteAllBytes(outputImagePath, new byte[] { 1, 2, 3 });
        return Task.CompletedTask;
    }
}

[Fact]
public async Task AddFileAsync_WithThumbnailService_SetsThumbnailPathOnceGenerated()
{
    var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
    var thumbnailService = new FakeThumbnailServiceForQueueTests();
    var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings, thumbnailService: thumbnailService);

    await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");
    for (var i = 0; i < 50 && vm.Items[0].ThumbnailPath is null; i++)
        await Task.Delay(10);

    vm.Items[0].ThumbnailPath.Should().NotBeNull();
    File.Exists(vm.Items[0].ThumbnailPath).Should().BeTrue();
    thumbnailService.RequestedSourcePaths.Should().ContainSingle().Which.Should().Be("C:\\video.mp4");

    if (vm.Items[0].ThumbnailPath is string path && File.Exists(path)) File.Delete(path);
}

[Fact]
public async Task AddFileAsync_WithoutThumbnailService_DoesNotThrowAndThumbnailPathStaysNull()
{
    var vm = MakeViewModel(); // no thumbnailService argument — the default null must be safe

    await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

    vm.Items[0].ThumbnailPath.Should().BeNull();
}

[Fact]
public async Task AddFileAsync_ThumbnailServiceThrows_DoesNotFailTheAddOrCrash()
{
    var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
    var thumbnailService = new FakeThumbnailServiceForQueueTests { ShouldThrow = true };
    var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings, thumbnailService: thumbnailService);

    var act = async () => await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

    await act.Should().NotThrowAsync();
    vm.Items[0].ThumbnailPath.Should().BeNull();
}
```

Add `using ApriConverter.Core.Abstractions;` to the top of `QueueViewModelTests.cs` if `IThumbnailService` isn't already reachable there (check first — it's in `ApriConverter.Core.Abstractions`, and this file likely already imports that namespace for `IMediaProbe`/`IConversionEngine`).

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test --filter "FullyQualifiedName~AddFileAsync_WithThumbnailService|FullyQualifiedName~AddFileAsync_WithoutThumbnailService|FullyQualifiedName~AddFileAsync_ThumbnailServiceThrows"`
Expected: compile error — no `thumbnailService` parameter, no `ThumbnailPath` property.

- [ ] **Step 3: Add `ThumbnailPath` to `JobItemViewModel`**

```csharp
[ObservableProperty] private string? _thumbnailPath;
```
(Add it near the other `[ObservableProperty]` fields, e.g. right after `_hasEdit`.)

- [ ] **Step 4: Add `thumbnailService` to `QueueViewModel`**

Add the field and constructor parameter:
```csharp
private readonly IThumbnailService? _thumbnailService;
```
```csharp
public QueueViewModel(IMediaProbe mediaProbe, IConversionEngine engine, IJobDefaultsSource jobDefaults, ILogger<QueueViewModel>? logger = null,
    ISettingsStore? settingsStore = null, Action<string>? notifyBatchFinished = null, IThumbnailService? thumbnailService = null)
{
    _mediaProbe = mediaProbe;
    _engine = engine;
    _jobDefaults = jobDefaults;
    _logger = logger ?? NullLogger<QueueViewModel>.Instance;
    _settingsStore = settingsStore;
    _notifyBatchFinished = notifyBatchFinished ?? (_ => { });
    _thumbnailService = thumbnailService;
    Items.CollectionChanged += (_, _) => HasItems = Items.Count > 0;
}
```

Add `using ApriConverter.Core.Abstractions;` if `IThumbnailService` isn't already imported (it should already be, since `IMediaProbe`/`IConversionEngine`/`ISettingsStore` are all in that same namespace and already imported).

In `AddFileAsync`, after `Items.Add(new JobItemViewModel(job));`, add a fire-and-forget thumbnail generation call:
```csharp
_queue.Add(job);
_jobsById[job.Id] = job;
var itemVm = new JobItemViewModel(job);
Items.Add(itemVm);
if (_thumbnailService is not null)
    _ = GenerateThumbnailAsync(itemVm, mediaFile);
```

Add the helper method (private, at the bottom of the class near `BuildOutputPath`):
```csharp
private async Task GenerateThumbnailAsync(JobItemViewModel itemVm, MediaFile mediaFile)
{
    try
    {
        var path = Path.Combine(Path.GetTempPath(), $"apriconverter-queuethumb-{itemVm.JobId}.jpg");
        var atTime = mediaFile.Duration > TimeSpan.Zero ? TimeSpan.FromSeconds(mediaFile.Duration.TotalSeconds * 0.1) : TimeSpan.Zero;
        await _thumbnailService!.GenerateThumbnailAsync(mediaFile.FilePath, atTime, path);
        itemVm.ThumbnailPath = path;
    }
    catch (Exception)
    {
        // Best-effort — a missing thumbnail just means the queue row falls back to the generic
        // file icon (see MainWindow.xaml's Visibility="{Binding ThumbnailPath, ...}" fallback).
    }
}
```

- [ ] **Step 5: Wire `App.xaml.cs`**

Find the existing `QueueViewModel`/`CompressQueueViewModel` factory registrations and add `sp.GetRequiredService<IThumbnailService>()` as the new trailing argument to both:
```csharp
services.AddSingleton(sp => new QueueViewModel(
    sp.GetRequiredService<IMediaProbe>(),
    sp.GetRequiredService<IConversionEngine>(),
    sp.GetRequiredService<OutputSettingsViewModel>(),
    sp.GetService<ILogger<QueueViewModel>>(),
    sp.GetRequiredService<ISettingsStore>(),
    message => MessageBox.Show(message, "ApriConverter", MessageBoxButton.OK, MessageBoxImage.Information),
    sp.GetRequiredService<IThumbnailService>()));
```
```csharp
services.AddSingleton(sp => new CompressQueueViewModel(
    sp.GetRequiredService<IMediaProbe>(),
    sp.GetRequiredService<IConversionEngine>(),
    sp.GetRequiredService<CompressionSettingsViewModel>(),
    sp.GetService<ILogger<QueueViewModel>>(),
    sp.GetRequiredService<ISettingsStore>(),
    message => MessageBox.Show(message, "ApriConverter", MessageBoxButton.OK, MessageBoxImage.Information),
    sp.GetRequiredService<IThumbnailService>()));
```
(Read the file first to get the exact current parameter list/formatting for both registrations — Phase 5 and the deep-audit round already changed these once each; match what's actually there today rather than assuming the exact snippet above is byte-for-byte current.)

- [ ] **Step 6: Run tests to verify they pass**

Run: `dotnet test --filter "FullyQualifiedName~AddFileAsync_WithThumbnailService|FullyQualifiedName~AddFileAsync_WithoutThumbnailService|FullyQualifiedName~AddFileAsync_ThumbnailServiceThrows"`
Expected: PASS.

- [ ] **Step 7: Run the full suite**

Run: `dotnet test`
Expected: previous total + 3, all passing.

- [ ] **Step 8: Commit**

```bash
git add src/ApriConverter.App/ViewModels/QueueViewModel.cs src/ApriConverter.App/ViewModels/JobItemViewModel.cs src/ApriConverter.App/App.xaml.cs tests/ApriConverter.Tests/QueueViewModelTests.cs
git commit -m "feat(app): generate a per-file thumbnail for queue rows (Convert and Compress)"
```

---

### Task 5: XAML — category tabs, clickable format tag + thumbnail in queue rows, quality-level segments

This task is XAML/UI only — no new ViewModel logic (Tasks 2-4 already built everything this task binds to). No new automated tests; verified by `dotnet build` (0 XAML errors) and a manual-check list, matching how every other pure-XAML task in this project has been handled.

**Files:**
- Modify: `src/ApriConverter.App/MainWindow.xaml`
- Create: `src/ApriConverter.App/Converters/PresetCategoryEqualsConverter.cs`
- Create: `src/ApriConverter.App/Converters/QualityLevelEqualsConverter.cs`
- Modify: `src/ApriConverter.App/Themes/Controls.xaml`

**Interfaces:**
- Consumes: `OutputSettingsViewModel.SelectedPresetCategory`/`FilteredPresets`/`SelectedQualityLevel` (Tasks 2-3), `CompressionSettingsViewModel.SelectedQualityLevel` (Task 3), `EditViewModel.SelectedQualityLevel` (Task 3), `JobItemViewModel.ThumbnailPath` (Task 4), `MainViewModel.OpenJobFormatDialogCommand` (Task 2).

- [ ] **Step 1: Add the two new converters**

`src/ApriConverter.App/Converters/PresetCategoryEqualsConverter.cs`:
```csharp
using System.Globalization;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Backs the preset-category tab segmented control bound to OutputSettingsViewModel.SelectedPresetCategory.</summary>
public sealed class PresetCategoryEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not PresetCategory category || parameter is not string paramText) return false;
        return Enum.TryParse<PresetCategory>(paramText, out var paramValue) && category == paramValue;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is string paramText && Enum.TryParse<PresetCategory>(paramText, out var paramValue))
            return paramValue;
        return Binding.DoNothing;
    }
}
```

`src/ApriConverter.App/Converters/QualityLevelEqualsConverter.cs`:
```csharp
using System.Globalization;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Backs the Low/Medium/High/Original quality-level segmented control. Returns false
/// for every segment when the bound value is Custom — by design, none of the four buttons show
/// as checked in that state (Custom is reached, never picked).</summary>
public sealed class QualityLevelEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not QualityLevel level || parameter is not string paramText) return false;
        return Enum.TryParse<QualityLevel>(paramText, out var paramValue) && level == paramValue;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is string paramText && Enum.TryParse<QualityLevel>(paramText, out var paramValue))
            return paramValue;
        return Binding.DoNothing;
    }
}
```

Register both in `src/ApriConverter.App/Themes/Controls.xaml`, next to the other converter declarations near the top of the file (e.g. right after `<conv:RotationDegreesEqualsConverter x:Key="RotationDegreesEqualsConverter"/>` if present, or alongside the other `conv:` entries):
```xml
<conv:PresetCategoryEqualsConverter x:Key="PresetCategoryEqualsConverter"/>
<conv:QualityLevelEqualsConverter x:Key="QualityLevelEqualsConverter"/>
```

- [ ] **Step 2: Add category tabs + quality-level segment to the Output Settings dialog**

In `src/ApriConverter.App/MainWindow.xaml`, find the "Пресет качества" section (search for `<TextBlock Text="Пресет качества"`). Replace the label + `ItemsControl` block:
```xml
<TextBlock Text="Пресет качества" Style="{StaticResource FieldLabelStyle}"/>
<ItemsControl ItemsSource="{Binding OutputSettings.Presets}" Margin="0,0,0,16">
    ...
</ItemsControl>
```
with a category-tab segmented control above the (now-filtered) preset grid, plus a "Свои настройки" tab that hides the preset grid and shows the quality-level segment + the existing exact-slider block wrapped in an `Expander`:

```xml
<TextBlock Text="Пресет" Style="{StaticResource FieldLabelStyle}"/>
<Border Style="{StaticResource SegContainerStyle}" HorizontalAlignment="Left" Margin="0,0,0,12">
    <StackPanel Orientation="Horizontal">
        <RadioButton GroupName="presetcat" Style="{StaticResource SegOptionFirstStyle}"
                     IsChecked="{Binding OutputSettings.SelectedPresetCategory, Converter={StaticResource PresetCategoryEqualsConverter}, ConverterParameter=Quality}">
            <StackPanel Orientation="Horizontal">
                <Path Width="14" Height="14" Stretch="Uniform" StrokeThickness="2" Margin="0,0,6,0"
                      Stroke="{Binding RelativeSource={RelativeSource AncestorType=RadioButton}, Path=Foreground}"
                      Data="M12 2 L15 9 L22 10 L17 15 L18 22 L12 19 L6 22 L7 15 L2 10 L9 9 Z"/>
                <TextBlock Text="Качество"/>
            </StackPanel>
        </RadioButton>
        <RadioButton GroupName="presetcat" Style="{StaticResource SegOptionStyle}"
                     IsChecked="{Binding OutputSettings.SelectedPresetCategory, Converter={StaticResource PresetCategoryEqualsConverter}, ConverterParameter=Device}">
            <StackPanel Orientation="Horizontal">
                <Path Width="14" Height="14" Stretch="Uniform" StrokeThickness="2" Margin="0,0,6,0"
                      Stroke="{Binding RelativeSource={RelativeSource AncestorType=RadioButton}, Path=Foreground}"
                      Data="M7 2 L17 2 A2 2 0 0 1 19 4 L19 20 A2 2 0 0 1 17 22 L7 22 A2 2 0 0 1 5 20 L5 4 A2 2 0 0 1 7 2 Z M11 19 L13 19"/>
                <TextBlock Text="Устройства"/>
            </StackPanel>
        </RadioButton>
        <RadioButton GroupName="presetcat" Style="{StaticResource SegOptionStyle}"
                     IsChecked="{Binding OutputSettings.SelectedPresetCategory, Converter={StaticResource PresetCategoryEqualsConverter}, ConverterParameter=Social}">
            <StackPanel Orientation="Horizontal">
                <Path Width="14" Height="14" Stretch="Uniform" StrokeThickness="2" Margin="0,0,6,0"
                      Stroke="{Binding RelativeSource={RelativeSource AncestorType=RadioButton}, Path=Foreground}"
                      Data="M18 8 A3 3 0 1 1 12 8 A3 3 0 0 1 18 8 Z M6 8 A3 3 0 1 1 12 8 M6 16 A3 3 0 1 1 10 19 M14 19 A3 3 0 1 1 18 16"/>
                <TextBlock Text="Соцсети"/>
            </StackPanel>
        </RadioButton>
    </StackPanel>
</Border>

<ItemsControl ItemsSource="{Binding OutputSettings.FilteredPresets}" Margin="0,0,0,16">
    <ItemsControl.ItemsPanel>
        <ItemsPanelTemplate>
            <UniformGrid Columns="2"/>
        </ItemsPanelTemplate>
    </ItemsControl.ItemsPanel>
    <ItemsControl.ItemTemplate>
        <DataTemplate>
            <Border Style="{StaticResource CardStyle}" Margin="0,0,8,8" Cursor="Hand" MouseLeftButtonUp="PresetCard_OnClick" Tag="{Binding}">
                <Border.BorderBrush>
                    <MultiBinding Converter="{StaticResource PresetSelectedBorderConverter}">
                        <Binding/>
                        <Binding Path="DataContext.OutputSettings.SelectedPreset" RelativeSource="{RelativeSource AncestorType=Window}"/>
                    </MultiBinding>
                </Border.BorderBrush>
                <StackPanel>
                    <TextBlock Text="{Binding Name}" Style="{StaticResource CardTitleStyle}"/>
                    <TextBlock Text="{Binding Description}" Style="{StaticResource CardMetaStyle}" TextWrapping="Wrap" Margin="0,4,0,0"/>
                </StackPanel>
            </Border>
        </DataTemplate>
    </ItemsControl.ItemTemplate>
</ItemsControl>

<Expander Header="Свои настройки" Margin="0,0,0,16">
    <StackPanel Margin="0,12,0,0">
        <TextBlock Text="Формат вывода" Style="{StaticResource FieldLabelStyle}"/>
        <Border Style="{StaticResource SegContainerStyle}" HorizontalAlignment="Left" Margin="0,0,0,12">
            <StackPanel Orientation="Horizontal">
                <RadioButton Content="MP4" GroupName="customfmt" Style="{StaticResource SegOptionFirstStyle}" IsChecked="{Binding OutputSettings.Container, Converter={StaticResource ContainerEqualsConverter}, ConverterParameter=Mp4}"/>
                <RadioButton Content="MKV" GroupName="customfmt" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding OutputSettings.Container, Converter={StaticResource ContainerEqualsConverter}, ConverterParameter=Mkv}"/>
                <RadioButton Content="WEBM" GroupName="customfmt" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding OutputSettings.Container, Converter={StaticResource ContainerEqualsConverter}, ConverterParameter=WebM}"/>
                <RadioButton Content="MOV" GroupName="customfmt" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding OutputSettings.Container, Converter={StaticResource ContainerEqualsConverter}, ConverterParameter=Mov}"/>
            </StackPanel>
        </Border>

        <TextBlock Text="Качество" Style="{StaticResource FieldLabelStyle}"/>
        <Border Style="{StaticResource SegContainerStyle}" HorizontalAlignment="Left" Margin="0,0,0,12">
            <StackPanel Orientation="Horizontal">
                <RadioButton Content="Низкое" GroupName="qualitylevel" Style="{StaticResource SegOptionFirstStyle}" IsChecked="{Binding OutputSettings.SelectedQualityLevel, Converter={StaticResource QualityLevelEqualsConverter}, ConverterParameter=Low}"/>
                <RadioButton Content="Среднее" GroupName="qualitylevel" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding OutputSettings.SelectedQualityLevel, Converter={StaticResource QualityLevelEqualsConverter}, ConverterParameter=Medium}"/>
                <RadioButton Content="Высокое" GroupName="qualitylevel" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding OutputSettings.SelectedQualityLevel, Converter={StaticResource QualityLevelEqualsConverter}, ConverterParameter=High}"/>
                <RadioButton Content="Как в оригинале" GroupName="qualitylevel" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding OutputSettings.SelectedQualityLevel, Converter={StaticResource QualityLevelEqualsConverter}, ConverterParameter=Original}"/>
            </StackPanel>
        </Border>

        <Expander Header="Расширенные настройки">
            <StackPanel Margin="0,12,0,0">
                <TextBlock Text="Способ задания качества" Style="{StaticResource FieldLabelStyle}"/>
                <Border Style="{StaticResource SegContainerStyle}" HorizontalAlignment="Left" Margin="0,0,0,8">
                    <StackPanel Orientation="Horizontal">
                        <RadioButton Content="По битрейту" GroupName="sizemode" Style="{StaticResource SegOptionFirstStyle}" IsChecked="{Binding OutputSettings.TargetSizeMode, Converter={StaticResource InverseBoolConverter}}"/>
                        <RadioButton Content="По размеру" GroupName="sizemode" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding OutputSettings.TargetSizeMode}"/>
                    </StackPanel>
                </Border>

                <Grid Margin="0,0,0,16" Visibility="{Binding OutputSettings.TargetSizeMode, Converter={StaticResource InverseBoolToVisibilityConverter}}">
                    <StackPanel>
                        <TextBlock Style="{StaticResource FieldLabelStyle}">
                            <Run Text="Битрейт видео: "/>
                            <Run Text="{Binding OutputSettings.VideoBitrateKbps, Mode=OneWay}"/>
                            <Run Text=" кбит/с"/>
                        </TextBlock>
                        <Slider Minimum="500" Maximum="25000" TickFrequency="100" IsSnapToTickEnabled="True"
                                Value="{Binding OutputSettings.VideoBitrateKbps}"
                                IsEnabled="{Binding OutputSettings.IsBitrateSliderEnabled}"/>
                        <TextBlock Text="Копирование потока (Copy) — без перекодирования, битрейт не задаётся" Style="{StaticResource BodyMutedStyle}" FontSize="12" Margin="0,4,0,0"
                                   Visibility="{Binding OutputSettings.IsBitrateSliderEnabled, Converter={StaticResource InverseBoolToVisibilityConverter}}"/>
                    </StackPanel>
                </Grid>
                <Grid Margin="0,0,0,16" Visibility="{Binding OutputSettings.TargetSizeMode, Converter={StaticResource BoolToVisibilityConverter}}">
                    <StackPanel>
                        <TextBlock Text="Целевой размер (МБ)" Style="{StaticResource FieldLabelStyle}"/>
                        <TextBox Text="{Binding OutputSettings.TargetSizeMb, UpdateSourceTrigger=PropertyChanged}" Margin="0,0,0,4"/>
                        <Slider Minimum="1" Maximum="2000" TickFrequency="1" IsSnapToTickEnabled="True"
                                Value="{Binding OutputSettings.TargetSizeMb}" Margin="0,0,0,4"/>
                        <TextBlock Style="{StaticResource BodyMutedStyle}" FontSize="12">
                            <Run Text="Расчётный битрейт видео: "/>
                            <Run Text="{Binding OutputSettings.VideoBitrateKbps, Mode=OneWay}"/>
                            <Run Text=" кбит/с"/>
                        </TextBlock>
                    </StackPanel>
                </Grid>
            </StackPanel>
        </Expander>
    </StackPanel>
</Expander>
```

(This moves the existing "Формат вывода" segmented control — which used to sit above "Способ задания качества" at the top of the whole dialog — INTO the "Свои настройки" expander, since format only makes sense to hand-pick there; presets on the other three tabs already carry their own container. Find the ORIGINAL top-level "Формат вывода" block near the top of the dialog — right after the `TextBlock Text="Настройки вывода"` title — and DELETE it from there, since it now lives inside "Свои настройки" instead: it would otherwise appear twice. Also delete the ORIGINAL "Способ задания качества" + bitrate/size `Grid` blocks and the `Border Background="{DynamicResource Accent100Brush}"` estimated-size readout from their old top-level position — the "Способ задания качества" is now nested under the "Расширенные настройки" expander above, keep the estimated-size readout too (add it right after the "Расширенные настройки" `Expander`, inside "Свои настройки", using the exact same markup as the original) so it's still visible for the manual/custom path:
```xml
<Border Background="{DynamicResource Accent100Brush}" Padding="12" Margin="0,12,0,0">
    <TextBlock FontFamily="{DynamicResource HeadingFontFamily}" FontWeight="SemiBold" FontSize="14" Foreground="{DynamicResource Accent700Brush}">
        <Run Text="Примерный размер файла: "/>
        <Run Text="{Binding OutputSettings.EstimatedSizeBytes, Mode=OneWay, Converter={StaticResource BytesToSizeConverter}}"/>
    </TextBlock>
</Border>
```
placed as the last child inside the "Свои настройки" `Expander`'s `StackPanel`, after the "Расширенные настройки" `Expander`.)

- [ ] **Step 3: Make the Convert queue row's format tag clickable + add the thumbnail**

Find the Convert queue row template (search for `Data="M14,2 L6,2 A2,2 0 0 0 4,4`, the file-icon `Path` at the start of the row). Replace:
```xml
<StackPanel Grid.Column="0" Orientation="Horizontal">
    <Path Width="16" Height="16" Stretch="Uniform" Stroke="{DynamicResource Neutral600Brush}" StrokeThickness="2"
          Data="M14,2 L6,2 A2,2 0 0 0 4,4 L4,20 A2,2 0 0 0 6,22 L18,22 A2,2 0 0 0 20,20 L20,8 Z M14,2 L14,8 L20,8"/>
    <TextBlock Text="{Binding FileName}" FontWeight="SemiBold" FontSize="13.5" Margin="10,0,0,0"
               TextTrimming="CharacterEllipsis" Foreground="{DynamicResource OnSurfaceBrush}"/>
</StackPanel>
```
with a version that shows the thumbnail when present, falling back to the same file icon otherwise:
```xml
<StackPanel Grid.Column="0" Orientation="Horizontal">
    <Grid Width="32" Height="24">
        <Path Width="16" Height="16" Stretch="Uniform" Stroke="{DynamicResource Neutral600Brush}" StrokeThickness="2"
              Data="M14,2 L6,2 A2,2 0 0 0 4,4 L4,20 A2,2 0 0 0 6,22 L18,22 A2,2 0 0 0 20,20 L20,8 Z M14,2 L14,8 L20,8"
              Visibility="{Binding ThumbnailPath, Converter={StaticResource NullToCollapsedConverter}, ConverterParameter=Invert}"/>
        <Border BorderBrush="{DynamicResource DividerBrush}" BorderThickness="1"
                Visibility="{Binding ThumbnailPath, Converter={StaticResource NullToCollapsedConverter}}">
            <Image Source="{Binding ThumbnailPath}" Stretch="UniformToFill" Width="32" Height="24"/>
        </Border>
    </Grid>
    <TextBlock Text="{Binding FileName}" FontWeight="SemiBold" FontSize="13.5" Margin="10,0,0,0"
               TextTrimming="CharacterEllipsis" Foreground="{DynamicResource OnSurfaceBrush}"/>
</StackPanel>
```
`NullToCollapsedConverter` (already registered, used elsewhere in this file) converts `null`/empty string to `Collapsed` and any non-empty string to `Visible` — that's the right polarity for the thumbnail `Border` (hidden until a path exists) but the INVERSE of what the fallback icon needs (icon must show exactly when there's NO thumbnail). Check the converter's actual current implementation (`src/ApriConverter.App/Converters/NullToCollapsedConverter.cs`) before assuming it supports a `ConverterParameter="Invert"` flip — if it doesn't already support that parameter, do NOT modify a converter shared by other bindings; instead add a small new one-off converter `ThumbnailFallbackVisibilityConverter` in the same file's namespace (mirrors `NullToCollapsedConverter` exactly but with the polarity flipped, registered as `x:Key="ThumbnailFallbackVisibilityConverter"` in `Controls.xaml`) and use that for the fallback `Path`'s `Visibility` instead of trying to parameterize the existing one.

Now make the format tag clickable. Find (in the same row, a few lines below):
```xml
<Border Style="{StaticResource TagBaseStyle}" Background="{DynamicResource Accent100Brush}">
    <TextBlock Text="{Binding TargetLabel}" Style="{StaticResource TagTextStyle}" Foreground="{DynamicResource Accent800Brush}"/>
</Border>
```
replace with a `Button` wrapping the same visual tag (reuse `BtnGhostStyle`'s hover behavior is unnecessary here — keep it visually identical to today, just clickable):
```xml
<Button Style="{StaticResource BtnGhostStyle}" Padding="0" Background="Transparent" BorderThickness="0"
        Command="{Binding DataContext.OpenJobFormatDialogCommand, RelativeSource={RelativeSource AncestorType=Window}}"
        CommandParameter="{Binding JobId}"
        ToolTip="Изменить формат этого файла">
    <Border Style="{StaticResource TagBaseStyle}" Background="{DynamicResource Accent100Brush}">
        <TextBlock Text="{Binding TargetLabel}" Style="{StaticResource TagTextStyle}" Foreground="{DynamicResource Accent800Brush}"/>
    </Border>
</Button>
```
(Check `BtnGhostStyle`'s current padding/background defaults in `Controls.xaml` — if wrapping it around the existing `Border` visibly changes the tag's appearance, e.g. through unwanted hover background, adjust by removing `Style="{StaticResource BtnGhostStyle}"` entirely and using a bare `<Button Background="Transparent" BorderThickness="0" Padding="0" Cursor="Hand" ...>` instead — the requirement is "the tag becomes clickable," not "the tag adopts the ghost-button hover style.")

- [ ] **Step 4: Add the thumbnail to the Compress queue row**

Find the Compress queue row template (search for `CompressQueue.Items` — it has its own, simpler row template from Phase 5, columns File/Size/Remove). Apply the exact same thumbnail-with-fallback pattern from Step 3 to its file-icon `Path` (same `Data=` value), without any clickable-tag change (Compress has no per-file format picker per spec §2.1).

- [ ] **Step 5: Add the quality-level segment to the Edit-screen Compression section**

In the `Expander Header="Сжатие"` block (Edit screen), find:
```xml
<Border Style="{StaticResource SegContainerStyle}" HorizontalAlignment="Left" Margin="0,0,0,12">
    <StackPanel Orientation="Horizontal">
        <RadioButton Content="По битрейту" GroupName="editsizemode" Style="{StaticResource SegOptionFirstStyle}" IsChecked="{Binding Editor.TargetSizeMode, Converter={StaticResource InverseBoolConverter}}"/>
        <RadioButton Content="По размеру" GroupName="editsizemode" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Editor.TargetSizeMode}"/>
    </StackPanel>
</Border>
```
Insert the quality-level segment immediately BEFORE this block, and wrap this existing block plus everything through the estimated-size `Border` in an `Expander Header="Расширенные настройки"` (matching the same simple/advanced split as Task 5 Step 2's dialog):
```xml
<Border Style="{StaticResource SegContainerStyle}" HorizontalAlignment="Left" Margin="0,0,0,12">
    <StackPanel Orientation="Horizontal">
        <RadioButton Content="Низкое" GroupName="editqualitylevel" Style="{StaticResource SegOptionFirstStyle}" IsChecked="{Binding Editor.SelectedQualityLevel, Converter={StaticResource QualityLevelEqualsConverter}, ConverterParameter=Low}"/>
        <RadioButton Content="Среднее" GroupName="editqualitylevel" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Editor.SelectedQualityLevel, Converter={StaticResource QualityLevelEqualsConverter}, ConverterParameter=Medium}"/>
        <RadioButton Content="Высокое" GroupName="editqualitylevel" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Editor.SelectedQualityLevel, Converter={StaticResource QualityLevelEqualsConverter}, ConverterParameter=High}"/>
        <RadioButton Content="Как в оригинале" GroupName="editqualitylevel" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Editor.SelectedQualityLevel, Converter={StaticResource QualityLevelEqualsConverter}, ConverterParameter=Original}"/>
    </StackPanel>
</Border>

<Expander Header="Расширенные настройки">
    <StackPanel Margin="0,12,0,0">
        <Border Style="{StaticResource SegContainerStyle}" HorizontalAlignment="Left" Margin="0,0,0,12">
            <StackPanel Orientation="Horizontal">
                <RadioButton Content="По битрейту" GroupName="editsizemode" Style="{StaticResource SegOptionFirstStyle}" IsChecked="{Binding Editor.TargetSizeMode, Converter={StaticResource InverseBoolConverter}}"/>
                <RadioButton Content="По размеру" GroupName="editsizemode" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Editor.TargetSizeMode}"/>
            </StackPanel>
        </Border>

        <StackPanel Visibility="{Binding Editor.TargetSizeMode, Converter={StaticResource InverseBoolToVisibilityConverter}}">
            <TextBlock Style="{StaticResource FieldLabelStyle}">
                <Run Text="Битрейт видео: "/>
                <Run Text="{Binding Editor.VideoBitrateKbps, Mode=OneWay}"/>
                <Run Text=" кбит/с"/>
            </TextBlock>
            <Slider Minimum="500" Maximum="25000" TickFrequency="100" IsSnapToTickEnabled="True"
                    Value="{Binding Editor.VideoBitrateKbps}"
                    IsEnabled="{Binding Editor.IsBitrateSliderEnabled}"/>
            <TextBlock Text="Копирование потока (Copy) — без перекодирования, битрейт не задаётся" Style="{StaticResource BodyMutedStyle}" FontSize="12" Margin="0,4,0,0"
                       Visibility="{Binding Editor.IsBitrateSliderEnabled, Converter={StaticResource InverseBoolToVisibilityConverter}}"/>
        </StackPanel>
        <StackPanel Visibility="{Binding Editor.TargetSizeMode, Converter={StaticResource BoolToVisibilityConverter}}">
            <TextBlock Text="Целевой размер (МБ)" Style="{StaticResource FieldLabelStyle}"/>
            <TextBox Text="{Binding Editor.TargetSizeMb, UpdateSourceTrigger=PropertyChanged}" Margin="0,0,0,4"/>
            <Slider Minimum="1" Maximum="2000" TickFrequency="1" IsSnapToTickEnabled="True"
                    Value="{Binding Editor.TargetSizeMb}" Margin="0,0,0,4"/>
            <TextBlock Style="{StaticResource BodyMutedStyle}" FontSize="12">
                <Run Text="Расчётный битрейт видео: "/>
                <Run Text="{Binding Editor.VideoBitrateKbps, Mode=OneWay}"/>
                <Run Text=" кбит/с"/>
            </TextBlock>
        </StackPanel>

        <Border Background="{DynamicResource Accent100Brush}" Padding="12" Margin="0,12,0,0">
            <TextBlock FontFamily="{DynamicResource HeadingFontFamily}" FontWeight="SemiBold" FontSize="14" Foreground="{DynamicResource Accent700Brush}">
                <Run Text="Примерный размер файла: "/>
                <Run Text="{Binding Editor.EstimatedSizeBytes, Mode=OneWay, Converter={StaticResource BytesToSizeConverter}}"/>
            </TextBlock>
        </Border>
    </StackPanel>
</Expander>
```
(This replaces the ENTIRE existing content of the `Expander Header="Сжатие"` `StackPanel` — the old flat sequence of size-mode toggle, bitrate/size fields, and the estimated-size `Border` — with: quality-level segment, then everything else nested one level deeper inside a new "Расширенные настройки" `Expander`. Read the current file first to get the exact existing block's start/end so nothing outside it is accidentally touched.)

- [ ] **Step 6: Add the quality-level segment to the Compress section**

Find the Compress section's "Настройки сжатия" `Border`/`CardStyle` block (search for `Text="Настройки сжатия"`). Apply the identical transformation as Step 5: insert a quality-level segment (GroupName `compressqualitylevel`) before the existing "По битрейту"/"По размеру" segmented control, then wrap that control plus the bitrate/size fields and the estimated-size `Border` in a new `Expander Header="Расширенные настройки"`, using `CompressionSettings.` bindings instead of `Editor.`:
```xml
<Border Style="{StaticResource SegContainerStyle}" HorizontalAlignment="Left" Margin="0,8,0,12">
    <StackPanel Orientation="Horizontal">
        <RadioButton Content="Низкое" GroupName="compressqualitylevel" Style="{StaticResource SegOptionFirstStyle}" IsChecked="{Binding CompressionSettings.SelectedQualityLevel, Converter={StaticResource QualityLevelEqualsConverter}, ConverterParameter=Low}"/>
        <RadioButton Content="Среднее" GroupName="compressqualitylevel" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding CompressionSettings.SelectedQualityLevel, Converter={StaticResource QualityLevelEqualsConverter}, ConverterParameter=Medium}"/>
        <RadioButton Content="Высокое" GroupName="compressqualitylevel" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding CompressionSettings.SelectedQualityLevel, Converter={StaticResource QualityLevelEqualsConverter}, ConverterParameter=High}"/>
        <RadioButton Content="Как в оригинале" GroupName="compressqualitylevel" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding CompressionSettings.SelectedQualityLevel, Converter={StaticResource QualityLevelEqualsConverter}, ConverterParameter=Original}"/>
    </StackPanel>
</Border>

<Expander Header="Расширенные настройки">
    <StackPanel Margin="0,12,0,0">
        <!-- existing "По битрейту"/"По размеру" Border, the two bitrate/size StackPanels, and the estimated-size Border move in here unchanged, with their bindings untouched (already CompressionSettings.*) -->
    </StackPanel>
</Expander>
```
(Read the current file first for the exact existing block to move — same caution as Step 5.)

- [ ] **Step 7: Build**

Run: `dotnet build`
Expected: 0 errors. XAML resource-key typos or malformed bindings surface here — fix any before proceeding.

- [ ] **Step 8: Run the full test suite**

Run: `dotnet test`
Expected: same total as after Task 4 (this task is UI-only, no new automated tests).

- [ ] **Step 9: Manual verification (report only — cannot be automated in this environment)**

Note in the task report: `dotnet run` was NOT executed (no GUI access in this environment). List what a human tester should check:
1. Output settings dialog shows 3 preset-category tabs (Качество/Устройства/Соцсети) plus a "Свои настройки" expander; switching tabs shows only that category's presets.
2. Inside "Свои настройки": picking "Низкое"/"Среднее"/"Высокое"/"Как в оригинале" sets a sensible bitrate immediately, without needing to open "Расширенные настройки"; dragging the exact kbps slider under "Расширенные настройки" un-highlights all four quality buttons.
3. In the Convert queue table, each row shows a real video thumbnail (once generated — may take a moment) instead of the generic file icon; clicking the target-format tag opens the Output settings dialog seeded with THAT file's current format, and Apply changes only that row's target format (other queued files and the global default for new files are unaffected).
4. The Compress queue table also shows thumbnails, but its rows have no clickable format control (format tag doesn't exist there — only File/Size/Remove, matching Phase 5).
5. The Edit screen's "Сжатие" section and the standalone "Сжатие" section (sidebar) both show the same quality-level segment + "Расширенные настройки" pattern as the Output settings dialog.

- [ ] **Step 10: Commit**

```bash
git add src/ApriConverter.App/MainWindow.xaml src/ApriConverter.App/Converters/PresetCategoryEqualsConverter.cs src/ApriConverter.App/Converters/QualityLevelEqualsConverter.cs src/ApriConverter.App/Themes/Controls.xaml
git commit -m "feat(app): preset category tabs, per-row thumbnails, clickable per-file format tag, and simple/advanced quality UI"
```

---

## Self-Review

**Spec coverage:**
- §3.1 (preset categories, category tabs) — Task 1 (data) + Task 5 Step 2 (UI). ✅
- §3.2 (thumbnails, per-file format picker) — Task 4 (thumbnails) + Task 2 (dialog job-mode) + Task 5 Steps 3-4 (UI). ✅
- §3.3 (simple quality slider, all three surfaces, Custom reentrancy, Original from source bitrate) — Task 3 (all three ViewModels) + Task 5 Steps 2/5/6 (UI). ✅
- §4 non-goals (no new formats, no Compress format picker, no drag-reorder, no CRF/2-pass) — none of the 5 tasks introduce any of these. ✅
- §2.1 (Compress gets quality slider but not format picker; thumbnails apply to both queues) — Task 4 applies thumbnails to both `QueueViewModel` instances uniformly; Task 5 Step 3 (clickable tag) is Convert-only, Step 4 (thumbnail) applies to Compress too; Task 5 Step 6 gives Compress the quality slider without any format control. ✅

**Placeholder scan:** no TBD/TODO; every step has literal code. The few "read the file first, the exact current text may have shifted" notes are deliberate — they tell the implementer to verify against a live file that earlier tasks in the same plan (or prior phases) may have altered, not a placeholder for missing content.

**Type consistency:** `JobEncodingRequestedEventArgs`/`JobEncodingRequested` (Task 2) is consumed by `MainViewModel`'s subscription with the same field names (`e.JobId`, `e.Encoding`). `SelectedQualityLevel`/`QualityLevel` (Task 1) is used identically across all three ViewModels in Task 3, and its four non-Custom names (`Low`/`Medium`/`High`/`Original`) match exactly what Task 5's `ConverterParameter` values reference. `ThumbnailPath` (Task 4) matches the binding path used in Task 5. `OpenJobFormatDialogCommand` (Task 2, generated from the `OpenJobFormatDialog` method name via `[RelayCommand]`) matches the command name Task 5's `Button` binds to.
