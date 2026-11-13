param([string]$ToolsDirectory = (Join-Path $PSScriptRoot '../tools'))
$ErrorActionPreference='Stop'
$ToolsDirectory=[IO.Path]::GetFullPath($ToolsDirectory)
$buildRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../.build'))
$scratch=Join-Path $buildRoot ('restore-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $scratch,$ToolsDirectory | Out-Null
function Fetch([string]$Url,[string]$Name,[string]$Hash) {
    $path=Join-Path $scratch $Name
    Invoke-WebRequest -Uri $Url -OutFile $path
    if((Get-FileHash -LiteralPath $path).Hash -ne $Hash) { throw "SHA256 mismatch: $Name" }
    return $path
}
try {
    $archive=Fetch 'https://github.com/GyanD/codexffmpeg/releases/download/9.0.2/ffmpeg-9.0.2-essentials_build.zip' 'ffmpeg.zip' '60f467265b1e312373dbcd92200c2618a74850f98d3d078e94296bb3fa2047ba'
    Expand-Archive -LiteralPath $archive -DestinationPath (Join-Path $scratch 'ffmpeg')
    foreach($name in @('ffmpeg.exe','ffprobe.exe')) {
        $file=Get-ChildItem (Join-Path $scratch 'ffmpeg') -Recurse -Filter $name -File | Select-Object -First 1
        if(!$file) {throw "Missing $name"}; Copy-Item -LiteralPath $file.FullName -Destination $ToolsDirectory
    }
    foreach($name in @('LICENSE','README.txt')) {
        $file=Get-ChildItem (Join-Path $scratch 'ffmpeg') -Recurse -Filter $name -File | Select-Object -First 1
        $destinationName=if($name -eq 'LICENSE') {'FFmpeg-LICENSE.txt'} else {'FFmpeg-README.txt'}
        if($file) { Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $ToolsDirectory $destinationName) }
    }
    $yt=Fetch 'https://github.com/yt-dlp/yt-dlp/releases/download/2026.10.26/yt-dlp.exe' 'yt-dlp.exe' 'f5389d3698ecde4ef06f4e6b1ce0294fe9ac1396228c8990b8d3416d6d177a7d'
    Copy-Item -LiteralPath $yt -Destination $ToolsDirectory
    $deno=Fetch 'https://github.com/denoland/deno/releases/download/v2.9.8/deno-x86_64-pc-windows-msvc.zip' 'deno.zip' 'cba84b26e0df5ae7f74fc66b86a95b866872a86292ebd84fa1e959927edd93bf'
    Expand-Archive -LiteralPath $deno -DestinationPath (Join-Path $scratch 'deno')
    Copy-Item -LiteralPath (Join-Path $scratch 'deno/deno.exe') -Destination $ToolsDirectory
    Get-ChildItem -LiteralPath $ToolsDirectory -Filter '*.exe' | Get-FileHash -Algorithm SHA256
} finally {
    $resolved=[IO.Path]::GetFullPath($scratch)
    if($resolved.StartsWith($buildRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -and (Test-Path -LiteralPath $resolved)) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}
