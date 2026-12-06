# ApriConverter 4.5.0

A local video and audio converter for Windows x64, built with Avalonia and .NET 10.

[Product Page](https://aprilarius.github.io/ApriConverter/) · [Русский](docs/README.ru.md) · [Changelog](CHANGELOG.md) · [Build](docs/BUILD.md) · [Tests](docs/TESTING.md) · [Known limitations](docs/KNOWN-ISSUES.md) · [Third-party components](THIRD-PARTY.md)

## Features

- Convert video to MP4 (H.264 / HEVC / AV1), MKV, MOV or AVI; export MP3, AAC, WAV, FLAC, and animated GIF / WebP.
- Compress to an approximate target size or constant quality with full GPU acceleration (NVIDIA NVENC, AMD AMF, Intel Quick Sync) and automatic CPU fallback, plus codec-thread budgets.
- Ready-to-use platform presets (Discord 10/25 MB, WhatsApp, Telegram, YouTube 1080p/4K) and JSON preset export/import.
- Queue files with individual profiles, queue-wide completion summary, post-queue actions (open folder, sleep, shutdown with cancelable countdown), and Watch Folder auto-processing.
- Preview results with A/B Source ↔ Result/Sample comparison, trim video, and recover incomplete outputs from History.
- Remove unwanted audio tracks without re-encoding (including 4K Dolby Vision and HDR10+ MKV with packet-level SHA-256 verification), or select audio by language.
- Extract and attach supported subtitles (including Dolby Vision / HDR10+ MKV), or burn an external SRT into video.
- Convert supported HDR sources to SDR, or explicitly preserve HDR10 on the verified 10-bit CPU route.
- Download media from multiple URLs (including MP3/FLAC audio with thumbnails/metadata and optional subtitles), keep processing history and remux complete files to MKV.
- Dark/light themes, window opacity, custom ApriGlass icon, Russian/English/Azerbaijani/Italian/German UI, and multilingual NSIS installer with optional Explorer context menu.

Source files and existing results are not overwritten. Work is staged per job; MP4/MOV results pass structural validation before publication. File-level profiles take precedence over defaults; editors apply changes explicitly.

## Download

[Release 4.5.0](https://github.com/Aprilarius/ApriConverter/releases/tag/v4.5.0) includes a Windows x64 installer, portable archive, project sources and SHA256 checksums. Binary packages are unsigned. Native corresponding-source inventory remains unfinished; see [THIRD-PARTY](THIRD-PARTY.md).

## Requirements

Windows 10/11 x64. A self-contained binary package does not require a separate .NET installation. Build requirements and pinned runtime-tool restoration are documented in [BUILD](docs/BUILD.md).

## Verification

Version 4.5.0 was audited end-to-end across all Core and Desktop modules and verified against all ten automated check suites (10/10 suites, 883 checks passing). See [TESTING](docs/TESTING.md) for details.

## License

ApriConverter project code is licensed under the [MIT License](LICENSE), copyright Aprilarius. Third-party components retain their own licenses and notices; MIT does not replace their terms. Binary redistribution has additional obligations for bundled native components; see [THIRD-PARTY](THIRD-PARTY.md).
