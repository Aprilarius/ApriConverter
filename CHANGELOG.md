# Changelog

## 4.5.0

- **Dolby Vision & HDR10+ lossless MKV workflows:** unlocked audio track pruning (`AudioPruneService`) and subtitle editing (`SubtitleService`) for 4K Dolby Vision and dynamic HDR10+ MKV files without re-encoding, with full packet SHA-256 and `HasDolbyVision`/`HasDynamicHdr` verification; fixed verification of MKV/MP4 files containing empty (0-packet) forced subtitle tracks.
- **Video preview & A/B compare overhaul:** fixed black-screen video viewport via 8px-aligned stride, `--vout=vmem`, and deferred display until the first decoded frame; redesigned preview drawer into a compact 16:9 horizontal layout; fixed paused A/B compare and paused unmute (pauses after first decoded frame with clamped seek position), `VLCState.Ended` timer cleanup, narrow-mode close button, and subtitle-burn sample preview label.
- **Core reliability & GPU encoding fixes:** fixed animated WebP export verification (`webp_pipe` `N/A` duration); fixed `av1_amf` quality mode (`-rc qvbr -qvbr_quality_level` instead of H.264 0–51 QP on AV1's 0–255 scale); fixed GPU zero-copy scaling upscaling small videos and portrait distortion on Quick Sync; clamped `h264_qsv` `-global_quality` to `1..51`; added `-movflags +faststart` to merged `yt-dlp` MP4 downloads; fixed `SubtitleService` seek verification (`-seek_timestamp 1`) and styled SRT verification in MP4; added free disk space check to `LosslessCutService`; fixed `WatchFolderService` parent-output filtering and >15s large-file copy timeout.
- **Desktop UI polish & installed-build fixes:** fixed `Program.Main` to use `ResolveDefaultDataFolder()` (`%LocalAppData%\ApriConverter`) so installed builds restore UI language and `SingleInstance` reliably; auto-load tracks on open in Audio Prune, Batch Audio, and Subtitle dialogs; auto-select fallback primary track when unchecking default audio; fixed `CommonOptionsButton` clearing selection, `ToggleTrim` availability, narrow-mode footer progress bar placement, `agCard` → `agPanel` dialog styling, `BatchAudioWindow` mute lock, and preset selection state.
- **Verification:** 10/10 automated check suites passing (883 checks total, 0 warnings, 0 errors).

## 4.0.0

- **GPU-first encoding:** automatic selection of verified GPU (`auto`) on first launch; unlocked GPU encoder selection in Target-Size and extended Quality modes; native GPU quality rate control (`-cq` for NVENC, `-rc cqp` for AMF, `-global_quality` for QSV), `-forced-idr`/`-forced_idr` in GPU VBR, `-tag:v hvc1` for HEVC MP4/MOV, and parallel startup detection for H.264/HEVC/AV1 hardware codecs.
- **New formats & presets:** added animated GIF (2-pass `palettegen`/`paletteuse`) and animated WebP (`libwebp`) exports for clips up to 60s; added platform presets (Discord 10 MB / 25 MB, WhatsApp, YouTube 1080p / 4K) and JSON preset export/import.
- **Automation & workflow:** added queue-wide completion summary, post-queue actions (Open folder, Sleep, Shutdown with cancelable 15-second countdown in MainWindow), Watch Folder (`WatchFolderService`) with stability debounce and cycle protection, and Partial Recovery UI inside History.
- **Downloader & Preview:** multi-URL batch downloads, `Audio · FLAC` mode with embedded thumbnail/metadata, optional subtitle downloads preserved beside output files, and A/B Source ↔ Result/Sample preview comparison at the current timestamp.
- **Installer & Infrastructure:** new high-resolution ApriGlass app icon (`16–256px`), multilingual NSIS installer (Russian, English, Italian, German) with optional Explorer context menu (`HKCU`), read-only GitHub Releases update checker with strict URL validation, and `%LocalAppData%\ApriConverter` profile path for new installs (while preserving portable `data/`).
- **Security & reliability hardening:** decomposed `ConversionService` into 3 modular partials; fixed `ProcessSupervisor` and service `ObjectDisposedException` races, `Hdr10Policy.Parse` malformed metadata crashes, `TimeSpan` ETA overflow, multi-blank-line SRT parsing, Windows registry `Properties` subkey GPU scan abort, `MainWindow.Closing` infinite cancel loop, unguarded `async void` handlers, bitmap disposal order, and `SingleInstance` / `OwnedJobStage` cleanup edge cases.

## 2.8.0

- Avalonia desktop application for Windows x64, with five UI languages and dark/light themes.
- Conversion/compression, file profiles, queue/preview, trim, audio-language selection, audio pruning, subtitle extraction/attachment/burn-in and the supported HDR routes.
- Validate downloaded MP4/MOV before final publication; reject invalid or fragmented outputs without overwriting existing results.
- Preserve and verify custom video/audio/subtitle titles across supported MKV/MP4 routes; read metadata tag names independently of case.
- Correct SRT validation when video begins later than the container timeline, while retaining rejection beyond the actual video end.
- Mark external SRT as required for burn-in and disable analysis/sample actions for empty input.
- Verify full static HDR10 records on copied subtitle/cut routes.
- Keep Schema 1, format indices 0..10, explicit profile application, owned staging/process cancellation and no-overwrite publication.
