# ApriConverter

A Windows desktop app for converting, compressing, downloading and upscaling video and audio — built on ffmpeg, yt-dlp and Real-ESRGAN (video2x), wrapped in a fast native WPF UI.

## Features

- **Convert** — batch convert video, audio, image and GIF files between formats (MP4, MOV, MKV, MP3, WAV, FLAC, JPG, PNG, WEBP, GIF and more), with quality presets for YouTube, mobile, Instagram Stories and custom bitrate/size targets.
- **Compress** — shrink video files by bitrate or target file size, with hardware-accelerated encoding when your GPU supports it.
- **Download** — grab video or audio from URLs via yt-dlp, with format and quality selection.
- **Upscale** — AI upscaling powered by Real-ESRGAN (via video2x), either by a fixed multiplier (2x/3x/4x) or to an exact target resolution.
- **History** — a searchable log of everything you've converted, compressed, downloaded or upscaled.
- Light and dark themes, English and Russian localization.

## Requirements

- Windows 10/11 (x64)
- Nothing else — the installer bundles ffmpeg, yt-dlp and video2x, so there's no separate setup step.

## Building from source

```
dotnet build ApriConverter.sln -c Release
```

The app targets .NET 8. Run the test suite with:

```
dotnet test tests/ApriConverter.Tests/ApriConverter.Tests.csproj
```

To build the Windows installer, publish a self-contained release build and run the NSIS script in `installer/`:

```
dotnet publish src/ApriConverter.App/ApriConverter.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o publish/App
makensis installer/ApriConverter.nsi
```

(Requires [NSIS](https://nsis.sourceforge.io/) installed.)

## Project layout

- `src/ApriConverter.App` — the WPF UI and view models
- `src/ApriConverter.Core` — shared models and abstractions
- `src/ApriConverter.FFmpeg` — ffmpeg process wrapper (conversion, compression, thumbnails, hardware-encoder detection)
- `src/ApriConverter.YtDlp` — yt-dlp process wrapper (downloads)
- `src/ApriConverter.Video2x` — video2x/Real-ESRGAN process wrapper (upscaling)
- `tests/ApriConverter.Tests` — the test suite
- `installer/` — the NSIS installer script

## License

All rights reserved.
