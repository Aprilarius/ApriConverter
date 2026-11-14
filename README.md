# ApriConverter 2.8.0

A local video and audio converter for Windows x64, built with Avalonia and .NET 10.

[Русский](docs/README.ru.md) · [Build](docs/BUILD.md) · [Tests](docs/TESTING.md) · [Known limitations](docs/KNOWN-ISSUES.md) · [Third-party components](THIRD-PARTY.md)

## Features

- Convert video to MP4, MKV, MOV or AVI; export MP3, AAC, WAV and FLAC.
- Compress to an approximate target size, with supported CPU/GPU encoding routes and a codec-thread budget.
- Queue files, apply individual profiles, preview results and trim video.
- Remove unwanted audio tracks without re-encoding, or select audio by language.
- Extract and attach supported subtitles, or burn an external SRT into video.
- Convert supported HDR sources to SDR, or explicitly preserve HDR10 on the supported CPU route.
- Download media from supported URLs, keep processing history and remux complete files to MKV.
- Dark/light themes, window opacity and Russian, English, Azerbaijani, Italian and German UI.

Source files and existing results are not overwritten. Work is staged per job; MP4/MOV results pass structural validation before publication. File-level profiles take precedence over defaults; editors apply changes explicitly.

## Download

[Release 2.8.0](https://github.com/Aprilarius/ApriConverter/releases/tag/v2.8.0) includes a Windows x64 installer, portable archive, project sources and SHA256 checksums. Binary packages are unsigned. Native corresponding-source inventory remains unfinished; see [THIRD-PARTY](THIRD-PARTY.md).

## Requirements

Windows 10/11 x64. A self-contained binary package does not require a separate .NET installation. Build requirements and pinned runtime-tool restoration are documented in [BUILD](docs/BUILD.md).

The 2.8.0 release uses the Avalonia application in this repository. Upscaling and the older WPF interface are not part of this version. Multi-clip editing and a queue-wide summary are not yet available. See [known limitations](docs/KNOWN-ISSUES.md).

## Verification

The preceding 2.8.0 functional build passed all ten source and published check suites (884 PASS per run) and 24 isolated installer checks. Public-package rebuild results are recorded separately in [TESTING](docs/TESTING.md); old results are not automatically assigned to new binaries.

## License

ApriConverter project code is licensed under the [MIT License](LICENSE), copyright Aprilarius. Third-party components retain their own licenses and notices; MIT does not replace their terms. Binary redistribution has additional obligations for bundled native components; see [THIRD-PARTY](THIRD-PARTY.md).
