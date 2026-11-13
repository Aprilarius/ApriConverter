param(
    [string]$DotnetPath='dotnet',
    [string]$ToolsDirectory=(Join-Path $PSScriptRoot '../tools'),
    [string]$ResultsDirectory=(Join-Path $PSScriptRoot ('../artifacts/stress/'+[guid]::NewGuid().ToString('N'))),
    [string]$PublishedDirectory,
    [switch]$LongMedia,
    [switch]$SkipBuild
)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$output=[IO.Path]::GetFullPath($ResultsDirectory)
$tools=(Resolve-Path -LiteralPath $ToolsDirectory).Path
if(Test-Path -LiteralPath $output){throw 'Use a new results directory; existing results are never overwritten'}
foreach($file in @('ffmpeg.exe','ffprobe.exe')){if(-not(Test-Path -LiteralPath (Join-Path $tools $file))){throw "Missing tool: $file"}}
New-Item -ItemType Directory $output | Out-Null
$temporary=@()
try {
    if(-not $SkipBuild){
        & $DotnetPath build (Join-Path $root 'tests/Apriconverter.Regressions') -c Release -m:1 -p:UseSharedCompilation=false *> (Join-Path $output 'build.log')
        if($LASTEXITCODE -ne 0){throw 'Stress harness build failed'}
    }
    $bin=Join-Path $root 'tests/Apriconverter.Regressions/bin/Release/net10.0'
    if($PublishedDirectory){
        $consumer=(Resolve-Path -LiteralPath $PublishedDirectory).Path
        $files=@('Apriconverter.Regressions.dll','Apriconverter.Regressions.deps.json','Apriconverter.Regressions.runtimeconfig.json','Avalonia.Headless.dll')
        foreach($file in $files){if(Test-Path -LiteralPath (Join-Path $consumer $file)){throw "Refusing to overwrite published file: $file"}}
        foreach($file in $files){$target=Join-Path $consumer $file; Copy-Item -LiteralPath (Join-Path $bin $file) -Destination $target; $temporary+=$target}
        $bin=$consumer
    }
    @{coreSha256=(Get-FileHash (Join-Path $bin 'Apriconverter.Core.dll')).Hash.ToLowerInvariant();desktopSha256=(Get-FileHash (Join-Path $bin 'apriconverter.dll')).Hash.ToLowerInvariant();consumer=$bin} | ConvertTo-Json | Set-Content (Join-Path $output 'consumer.json')
    $mode=if($LongMedia){'--long-media-only'}else{'--stress-only'}
    & $DotnetPath (Join-Path $bin 'Apriconverter.Regressions.dll') $tools $output $mode *> (Join-Path $output 'stress.log')
    $code=$LASTEXITCODE
    if($code -ne 0){throw "Stress checks failed ($code); inspect stress.log/stress-results.json"}
    Write-Output "Stress checks passed. Results: $output"
} finally {foreach($file in $temporary){Remove-Item -LiteralPath $file -Force}}
