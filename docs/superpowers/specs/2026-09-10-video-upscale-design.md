# Video Upscale Section — Design

> Spec for a new "Апскейл" (Upscale) section, following the same architecture already
> established for Download/yt-dlp this session. Implementation should follow
> superpowers:writing-plans → superpowers:subagent-driven-development (or executing-plans).

**Goal:** Add a sixth top-level section that upscales a local video file's resolution using
RealESRGAN (via the free, open-source `video2x` CLI), with the same Empty/Queue-table/Progress-
screen UX already used by Convert/Compress/Download.

**Tech stack:** New `ApriConverter.Video2x` process-shelling project (mirrors
`ApriConverter.YtDlp`), a bundled portable `video2x.exe` + its runtime DLLs + one RealESRGAN
model, new Core models, a `UpscaleQueueViewModel`/`UpscaleJobItemViewModel` pair, and a new
MainWindow.xaml section.

## Global Constraints

- Only RealESRGAN in v1 — no libplacebo/Anime4K, no RealCUGAN, no RIFE frame interpolation.
- One bundled model: `realesr-animevideov3` (x2 and x4 `.bin`/`.param` pairs only — drop x3 and
  the `realesrgan-plus*` variants entirely, per the size findings below). No model picker.
- Upscale mode is a toggle: **Multiplier** (×2 / ×4) or **Target resolution** (720p/1080p/1440p/4K).
- Concurrency is hardcoded to 1, always — never reads `SimultaneousConversions` from Settings.
- Requires a Vulkan-capable GPU. No CPU fallback exists for RealESRGAN — verified: the ncnn
  compute path only runs on a Vulkan device. Detect this at startup and degrade gracefully.
- Shared default output folder (same as Convert/Compress/Download) — no separate setting.
- History integration (`JobFinished` event + `HistoryViewModel.TrackUpscaleQueue`) ships in v1,
  not deferred — Download's initial version shipped without this and it had to be retrofitted
  later this session; build it in from the start this time.

## Real video2x findings (verified against the actual v6.4.0 Windows binary, not guessed)

Downloaded `video2x-windows-amd64.zip` (the CLI-only release asset, no Qt6 GUI) from
`k4yt3x/video2x` release 6.4.0 and ran it directly on this machine (a real AMD Radeon RX 9070,
confirmed Vulkan 1.4.349) — not simulated.

**License:** AGPLv3. Integrated the same way ffmpeg (GPL/LGPL) and yt-dlp (Unlicense) already
are — a separate bundled process invoked via `Process.Start`, never linked — so this is mere
aggregation and doesn't trigger AGPL's copyleft/network-use obligations. Bundle
`tools/video2x/README.md` noting the license, same pattern as `tools/ffmpeg/README.md`.

**Distribution size — real numbers, not estimates:**
- Full downloaded zip: 197 MB compressed, 300 MB extracted.
- Of that, `include/`, `cmake/`, `pkgconfig/` (dev headers/build files, ~2 MB) are NOT needed at
  runtime — exclude them from what we bundle.
- The DLLs + `video2x.exe` alone: **163 MB**. This is real, unavoidable weight — video2x bundles
  its own ffmpeg codec DLLs (`avcodec-61.dll` etc.) plus the ncnn/Vulkan runtime
  (`librealesrgan-ncnn-vulkan.dll`, `ncnn.dll`, ...). These are NOT interchangeable with this
  app's own bundled `tools/ffmpeg/ffmpeg.exe` — video2x.exe is dynamically linked against its
  own specific DLL versions, and substituting ours is an ABI risk not worth taking. **Accept the
  redundancy.**
- Full `models/realesrgan/` folder: 45 MB across 5 model files. Trimming to just
  `realesr-animevideov3-x2.bin`/`.param` and `-x4.bin`/`.param` (dropping `-x3`,
  `realesrgan-plus-anime-x4` at 8.9 MB, and `realesrgan-plus-x4` at 33 MB) brings this down to
  **~2.5 MB**.
- **Net addition to the installer: roughly 165 MB** (163 MB runtime + ~2.5 MB trimmed models).
  This is a real, user-visible size increase — mention it in the release notes / to the user when
  the installer is rebuilt, the same way the Download feature's own size increase (yt-dlp.exe)
  was not hidden.
- Also need `models/realesrgan/` to keep its directory structure — video2x looks up model files
  by relative path from its own executable directory (mirrors how `--ffmpeg-location` works for
  yt-dlp), so the App csproj must copy the whole `tools/video2x/` folder recursively, not a
  single file like `ffmpeg.exe`/`yt-dlp.exe` are today.

**Confirmed CLI syntax** (from `video2x.exe --help`, not the possibly-stale public docs):
```
video2x -i <input> -o <output> -p realesrgan [-s <2|4> | -w <width> -h <height>]
         --realesrgan-model realesr-animevideov3 [-d <gpu-index>] -c libx264
```
- `-l / --list-devices` lists Vulkan GPUs (see capability-probe finding below).
- `-s` (scaling factor) and `-w`/`-h` (target dimensions) are mutually exclusive ways to size the
  output — this is exactly the Multiplier-vs-TargetResolution toggle already agreed on.
- `--realesrgan-model` defaults to `realesr-animevideov3` already — matches the "one bundled
  model" decision; the arg still needs to be passed explicitly for clarity/future-proofing.
- `--no-progress` suppresses the progress bar entirely — must NOT pass this flag, since progress
  parsing depends on it being on (the default).

**Vulkan capability probe:** `video2x.exe --list-devices` (or `-l`) prints one block per GPU to
**stdout**, e.g.:
```
0. AMD Radeon RX 9070
	Type: Discrete GPU
	Vulkan API Version: 1.4.349
	Driver Version: 2.0.395
	Device ID: 0x7550
```
Exit code was 0 with output present on this real Vulkan-capable machine. Presence of at least one
numbered line is the capability signal — parse "at least one line starting with a digit followed
by `.`" rather than trying to fully parse the GPU's name/specs (nothing else in this app's UI
needs those details for v1). The exact output/exit-code shape on a genuinely Vulkan-incapable
machine could NOT be verified here (no such machine available) — the implementer must treat
"empty output" defensively as "no GPU available" and not crash, and should re-verify this
specific edge case (ideally against a VM or a machine with Vulkan disabled) before shipping.

**Progress line format — real capture, this is the one previously-unknown fact this whole spec
existed to resolve:**
- All progress AND log output goes to **STDOUT** (matches yt-dlp's convention, unlike ffmpeg's
  stderr). Stderr only carries the ncnn/Vulkan device capability dump at process start (not
  useful for progress).
- Progress updates are carriage-return-terminated in-place updates, each PRECEDED by an ANSI
  "clear line" escape sequence: literally `\r\x1b[K` immediately before the field text. Example
  captured line content (after the escape prefix):
  ```
  frame=4/20 (20.00%); fps=inf; elapsed=00:00:00; remaining=00:00:00
  ```
- `StreamReader.ReadLineAsync()` was already confirmed this session to split on a bare `\r` (not
  just `\n`/`\r\n`), so each progress update DOES arrive as its own line — but every such line
  starts with the raw escape bytes `\x1b[K` before the real content. The parser must strip a
  leading ANSI CSI "clear line" sequence (or more generally match the `frame=` token anywhere in
  the line rather than assuming the line starts cleanly) before running the same
  `key=value`-with-percent-in-parens token scan already proven for `FFmpegProgressParser`.
- Percent complete is already computed by video2x itself (the `(20.00%)` in `frame=N/M (X%)`) —
  no need to divide current-frame by total-frame ourselves, unlike ffmpeg's parser which must
  compute percent from time/duration.
- Confirmed edge case: `fps=inf` appears on very short clips (too few frames for a stable rate).
  `double.TryParse("inf", ...)` with `CultureInfo.InvariantCulture` does NOT parse this (.NET
  expects the literal `"Infinity"`, not `"inf"`) — this must fail gracefully to a 0.0 fallback,
  the same defensive pattern `FFmpegProgressParser`/`YtDlpProgressParser` already use for their
  own "value not available yet" cases (`speed=N/A`, `at Unknown B/s`).
- `remaining=` is already an `hh:mm:ss`-formatted ETA — parse it the same way
  `FFmpegProgressParser.TryParseFfmpegTime` already does, no need to compute a fresh ETA from
  speed × remaining-duration like ffmpeg's own parser must.
- The startup banner also prints `Using Vulkan device: <name>` and
  `Press [space] to pause/resume, [q] to abort.` — the latter implies video2x reads stdin for
  interactive pause; since this app doesn't attach an interactive console or forward keystrokes,
  those keys are simply never sent — no functional impact, cancellation still works via killing
  the process (`entireProcessTree: true`), the same mechanism already used for ffmpeg/yt-dlp.

**End-to-end verification performed:** generated a 2-second 320×240 synthetic test clip with the
app's own bundled ffmpeg, ran `video2x.exe -i tiny.mp4 -o tiny_up.mp4 -p realesrgan -s 2` for
real, and confirmed via ffprobe that the output is genuinely 640×480 (exact ×2) — not a
simulated or assumed result. All test artifacts deleted immediately after.

## Architecture

**New Core models** (`ApriConverter.Core.Models`):
- `UpscaleMode { Multiplier, TargetResolution }`
- `UpscaleMultiplier { X2, X4 }`
- `UpscaleResolution { P720, P1080, P1440, P2160 }`
- `UpscaleProgress(double PercentComplete, int CurrentFrame, int TotalFrames, double Fps, TimeSpan? Eta)`
- `UpscaleJob` — mirrors `DownloadJob`'s shape: `Id`, `SourceFilePath`, `Mode`, `Multiplier`,
  `Resolution`, `OutputFilePath`, `Status` (reuse the existing `JobStatus` enum), `ProgressPercent`,
  `Eta`, `Fps`, `ErrorMessage`.

**New Core abstraction:**
```csharp
public interface IVideo2xService
{
    Task<bool> IsUpscaleAvailableAsync(CancellationToken ct = default); // wraps --list-devices
    Task UpscaleAsync(UpscaleJob job, IProgress<UpscaleProgress> progress, CancellationToken ct = default);
}
```
Plus `Video2xNotFoundException` (bundled exe missing) and `Video2xUpscaleException` (wraps raw
stderr/stdout tail on a non-zero exit), mirroring `YtDlpNotFoundException`/`YtDlpDownloadException`
exactly.

**New `ApriConverter.Video2x` project** (mirrors `ApriConverter.YtDlp` exactly):
- `IVideo2xLocator`/`Video2xLocator` — same `tools/<name>/<exe>` bundled-path convention.
- `Video2xProgressParser` — the ANSI-strip + `frame=N/M (X%); fps=Y; ...; remaining=HH:MM:SS`
  token scanner described above.
- `Video2xService` — shells out exactly like `YtDlpService`, draining both stdout and stderr
  concurrently (the same "undrained pipe buffer hangs the process" reasoning already documented
  in every other process-runner in this codebase), reading stdout line-by-line for progress.

**Capability detection at startup:** a new `Video2xCapabilities` singleton (mirrors
`HardwareCapabilities`'s "detect once, async, non-blocking, cache for the session" pattern) whose
`DetectAsync` calls `IVideo2xService.IsUpscaleAvailableAsync()` right alongside the existing
hardware-encoder detection in `App.xaml.cs`'s `DetectHardwareCapabilitiesAsync`.

**`UpscaleQueueViewModel`/`UpscaleJobItemViewModel`:** near-verbatim copies of
`DownloadQueueViewModel`/`DownloadJobItemViewModel`'s state machine (Empty/Queue-table/Progress,
`ShowProgressScreen` persisting until acknowledged, per-row Cancel, `BuildOutputPath` collision
avoidance) adapted for `UpscaleJob`. Concurrency is NOT configurable — `Configure()` either
doesn't exist on this ViewModel or is a no-op that always pins the limit to 1, whichever reads
more clearly during implementation. `ShowEmptyState` additionally gates on
`Video2xCapabilities.IsAvailable`, showing a distinct "GPU required" message instead of the
normal add-file form when false.

**History integration:** `JobFinished` event on `UpscaleQueueViewModel` (identical shape to
`DownloadQueueViewModel.JobFinished`), a `HistoryViewModel.TrackUpscaleQueue`/`Add(UpscaleJobItemViewModel)`
overload, wired in `MainViewModel`'s constructor alongside the other two `TrackQueue`/
`TrackDownloadQueue` calls — from the first commit, not retrofitted.

**UI:** sixth sidebar entry "Апскейл" (icon: an expanding-arrows or magnifying-glass-plus glyph,
distinct from Download's icon), positioned after "Скачать" and before "История". New
`AppSection.Upscale` in `NavigationViewModel`, a `SideNavUpscaleStyle` in `Controls.xaml` (own
`IsUpscaleActive` trigger — the earlier audit already flagged that reusing another section's nav
style silently mis-highlights two tabs at once). Empty/Queue-table/Progress states mirror
Download's XAML structure: file picker (native `OpenFileDialog`, not a URL box) in the empty
state, mode toggle (segmented control: Multiplier / Target resolution) with a second control
underneath for the chosen mode's specific values (×2/×4 segmented, or a resolution ComboBox),
thumbnail + filename + format tag in the queue table, and duration/fps/ETA stats under the
progress bar exactly like Convert/Compress/Download already show.

## Error handling

- `Video2xNotFoundException` (bundled exe missing) → same friendly-message pattern as
  `FFmpegNotFoundException`/`YtDlpNotFoundException`.
- Vulkan unavailable at startup → Empty state shows an explanatory message, no add-file UI at
  all (mirrors the "recommended" answer from brainstorming: probe once, degrade gracefully).
- A mid-run failure (video2x exits non-zero) → `Video2xUpscaleException` wraps the stderr/stdout
  tail, translated to one generic friendly message in the App layer (no attempt to parse
  video2x's own error text into specific categories for v1 — that's the same scope decision
  already made for yt-dlp's `Download_DownloadError`).
- Cancel/Pause → kill the process tree (`entireProcessTree: true`), delete the partial output
  file — identical to how `DownloadQueueViewModel.RunJobAsync`'s `OperationCanceledException`
  branch already handles this.

## Testing

- `Video2xProgressParserTests` using the REAL captured line content above (including the
  ANSI-prefix stripping and the `fps=inf` edge case) — not synthetic guesses, following the same
  rigor `FFmpegProgressParserTests`/`YtDlpProgressParserTests` already established.
- `Video2xServiceTests` for the Vulkan-capability-probe parsing (a fake "device list" stdout
  string → `true`, empty string → `false`).
- `UpscaleQueueViewModelTests`/`UpscaleJobItemViewModelTests` mirroring the Download equivalents
  test-for-test where the behavior is identical (Empty/Queue/Progress state transitions,
  output-path collision avoidance, `JobFinished` → History propagation, cancel-with-stale-id
  no-op — the last one specifically because that exact bug was just found and fixed in
  `QueueViewModel.CancelJob` this session; don't reintroduce it here).
- A real end-to-end smoke run (short synthetic clip → real `video2x.exe` → ffprobe-verified
  output dimensions) before considering the feature done, matching the rigor already applied to
  yt-dlp — artifacts deleted immediately after, as already practiced.

## Self-review

- Placeholders: none — every field/flag/exception name above is concrete.
- Contradictions: none found — the "hardcoded concurrency=1" and "no Settings integration" are
  consistent throughout.
- Scope: intentionally narrow (RealESRGAN only, one model, two sizing modes) per the user's own
  answers; libplacebo/RealCUGAN/RIFE are explicitly out of scope and not referenced as future
  work inside any task-sized unit.
- Ambiguity resolved: the Vulkan-unavailable exact CLI behavior is flagged as unverified and
  explicitly called out as something the implementer must re-check rather than silently assumed.
