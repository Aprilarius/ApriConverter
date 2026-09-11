# ApriConverter

Hey! This is ApriConverter, a little desktop app I built for Windows because I got tired of juggling five different tools every time I needed to convert a video, squeeze a file down to a smaller size, grab something off the internet, or make an old clip look sharper with AI upscaling. So I put it all in one place.

It runs on ffmpeg, yt_dlp and Real ESRGAN under the hood, wrapped in a native WPF interface that tries to feel fast and out of your way.

## What it can do

Convert lets you batch convert video, audio, image and GIF files between formats like MP4, MOV, MKV, MP3, WAV, FLAC, JPG, PNG, WEBP and GIF, with presets for YouTube, mobile, Instagram Stories or your own custom bitrate and target size.

Compress shrinks video files by bitrate or by a target file size, and it will use your GPU for hardware accelerated encoding when it can.

Download pulls video or audio straight from a URL using yt_dlp, with format and quality options.

Upscale uses Real ESRGAN through video2x to make video sharper, either by a fixed multiplier like 2x, 3x or 4x, or straight to an exact resolution you pick.

History keeps a searchable log of everything you have converted, compressed, downloaded or upscaled, so you can always find that file again.

There is also a light and dark theme, plus English and Russian localization, because I wanted it to feel comfortable for more than just me.

## What you need

Just Windows 10 or 11, 64 bit. The installer already bundles ffmpeg, yt_dlp and video2x inside it, so there is nothing extra to install or configure.

## Building it yourself

If you want to build from source, it targets .NET 8:

```
dotnet build ApriConverter.sln -c Release
```

Run the test suite with:

```
dotnet test tests/ApriConverter.Tests/ApriConverter.Tests.csproj
```

To build the actual Windows installer, publish a self contained release build and then run the NSIS script:

```
dotnet publish src/ApriConverter.App/ApriConverter.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o publish/App
makensis installer/ApriConverter.nsi
```

You will need NSIS installed for that last step.

## How the project is organized

`src/ApriConverter.App` holds the WPF interface and view models.

`src/ApriConverter.Core` holds shared models and abstractions used everywhere else.

`src/ApriConverter.FFmpeg` wraps the ffmpeg process for converting, compressing, thumbnails and hardware encoder detection.

`src/ApriConverter.YtDlp` wraps yt_dlp for downloads.

`src/ApriConverter.Video2x` wraps video2x and Real ESRGAN for upscaling.

`tests/ApriConverter.Tests` is the test suite.

`installer` holds the NSIS installer script.

## License

MIT. Do whatever you want with it, just check the LICENSE file for the details.
