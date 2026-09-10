# video2x binary

`video2x.exe` and its runtime DLLs in this folder are downloaded from the official releases at
https://github.com/k4yt3x/video2x/releases (AGPLv3 licensed) and are copied next to the app
output during build (see `ApriConverter.App.csproj`). They are excluded from git (see
`.gitignore`) — re-download the `video2x-windows-amd64.zip` asset from the releases page above
after a fresh clone, and copy `video2x.exe`, every `*.dll` next to it, and
`models/realesrgan/realesr-animevideov3-{x2,x4}.{bin,param}` into this folder (the `include/`,
`cmake/`, `pkgconfig/` folders and every other model file in the release archive are not needed
at runtime and should not be copied).

video2x is integrated the same way ffmpeg (GPL/LGPL) and yt-dlp (Unlicense) already are in this
app: as a separate bundled process invoked via `Process.Start`, never linked into this app's own
binary — mere aggregation, not a derivative work, so AGPLv3's copyleft and network-use clauses do
not apply to this app's own source.
