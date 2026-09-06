# FFmpeg binaries

`ffmpeg.exe` and `ffprobe.exe` in this folder are downloaded from the official
Windows builds at https://www.gyan.dev/ffmpeg/builds/ (essentials build,
LGPL/GPL licensed) and are copied next to the app output during build (see
`ApriConverter.App.csproj`). They are excluded from git (see `.gitignore`) —
re-run the download step above after a fresh clone.
