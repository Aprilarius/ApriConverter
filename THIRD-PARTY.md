# Third-party components

ApriConverter's own project code is MIT-licensed, copyright Aprilarius. The MIT license does not replace licenses on fonts, native codecs, runtime libraries or tools. Full retained notices are in licenses/ and, for the runtime FFmpeg build, tools/FFmpeg-LICENSE.txt and tools/FFmpeg-README.txt after tool restoration.

| Component | Version | License / upstream |
|---|---|---|
| Avalonia |12.1.5|MIT — https://github.com/AvaloniaUI/Avalonia |
| CommunityToolkit.Mvvm |8.4.2|MIT — https://github.com/CommunityToolkit/dotnet |
| .NET runtime |10.0.14|MIT and third-party notices — https://github.com/dotnet/runtime |
| SkiaSharp |3.119.4|MIT and native notices — https://github.com/mono/SkiaSharp |
| HarfBuzzSharp |8.3.1.3|Retained license/native notices in licenses/ |
| MicroCom.Runtime |0.11.6|MIT — retained notice in licenses/ |
| Tmds.DBus.Protocol |0.94.1|MIT — retained notice in licenses/ |
| Onest |2.001|SIL OFL1.1 — https://github.com/simpals/onest |
| Inter |bundled Avalonia font assets|SIL OFL1.1 — https://github.com/rsms/inter |
| FFmpeg/ffprobe |9.0.2 essentials build|GPLv3-or-later — https://www.gyan.dev/ffmpeg/builds/ |
| yt-dlp |2026.10.26|Upstream license and bundled-component notices — https://github.com/yt-dlp/yt-dlp |
| Deno |2.9.8|MIT — https://github.com/denoland/deno |
| LibVLCSharp |3.10.2|LGPL2.1-or-later — https://code.videolan.org/videolan/LibVLCSharp |
| VideoLAN.LibVLC.Windows |3.0.24|VideoLAN licenses and plugin-specific notices — https://code.videolan.org/videolan/libvlc-nuget |
| NSIS/MUI2 |3.13|Retained NSIS component terms — https://nsis.sourceforge.io/ |

The exact Gyan FFmpeg build is GPLv3, not an arbitrary LGPL-only FFmpeg build. Its source revision is946fcce07b, and its README records build configuration and external-library revisions. Library/plugin conditions must be considered for the exact native payload; the package name alone does not establish every shipped file's license.

Relevant upstream source locations:

- FFmpeg: https://github.com/FFmpeg/FFmpeg/commit/946fcce07b
- VLC3.0.24: https://download.videolan.org/pub/videolan/vlc/3.0.24/vlc-3.0.24.tar.xz
- LibVLC packaging: https://code.videolan.org/videolan/libvlc-nuget
- FFmpeg redistribution guidance: https://ffmpeg.org/legal.html

Native binary redistribution requires corresponding source/build information under the applicable licenses. A list of upstream URLs is not, by itself, a verified complete corresponding-source bundle. Version 2.8.0 binary assets have been published. The complete native source inventory remains an open item; publication does not certify that separate requirement. No new license is assigned to third-party code.

Core processing also incorporates services from the same owner's NexaConvert project: https://github.com/Aprilarius/NexaConvert . The desktop application uses Avalonia; no second application executable or WinUI wrapper is included.
