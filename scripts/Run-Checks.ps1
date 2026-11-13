param(
    [string]$DotnetPath='dotnet',
    [string]$ToolsDirectory=(Join-Path $PSScriptRoot '../tools'),
    [string]$ResultsDirectory=(Join-Path $PSScriptRoot ('../artifacts/checks/'+[guid]::NewGuid().ToString('N'))),
    [string]$PublishedDirectory,
    [switch]$SkipBuild
)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$tools=[IO.Path]::GetFullPath($ToolsDirectory)
$output=[IO.Path]::GetFullPath($ResultsDirectory)
if(Test-Path -LiteralPath $output){throw 'Use a new results directory; existing results are never overwritten'}
foreach($tool in @('ffmpeg.exe','ffprobe.exe','yt-dlp.exe','deno.exe')){
    if(-not(Test-Path -LiteralPath (Join-Path $tools $tool))){throw "Restore tools first: $tool"}
}
if($PublishedDirectory){$PublishedDirectory=(Resolve-Path -LiteralPath $PublishedDirectory).Path}
New-Item -ItemType Directory -Path $output | Out-Null
Push-Location $root
$temporary=@(); $results=@()
try {
    if(-not $SkipBuild){
        & $DotnetPath build ApriConverter.slnx -c Release -m:1 -p:UseSharedCompilation=false *> (Join-Path $output 'build.log')
        if($LASTEXITCODE -ne 0){throw 'Build failed; see build.log'}
    }
    $fixtures=Join-Path $output 'fixtures'; New-Item -ItemType Directory $fixtures | Out-Null
    $source=Join-Path $fixtures 'video.mkv'; $merge=Join-Path $fixtures 'Тест & merge ; исходник.mkv'
    & (Join-Path $tools 'ffmpeg.exe') -v error -nostdin -n -f lavfi -i 'testsrc2=size=640x360:rate=25:duration=18' -f lavfi -i 'sine=frequency=440:duration=18' -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a pcm_s16le $source *> (Join-Path $output 'fixture-video.log')
    if($LASTEXITCODE -ne 0){throw 'Video fixture generation failed'}
    & (Join-Path $tools 'ffmpeg.exe') -v error -nostdin -n -f lavfi -i 'testsrc2=size=160x90:rate=25:duration=3' -f lavfi -i 'sine=frequency=440:duration=3' -f lavfi -i 'sine=frequency=880:duration=3' -map 0:v -map 1:a -map 2:a -c:v libx264 -pix_fmt yuv420p -c:a pcm_s16le $merge *> (Join-Path $output 'fixture-merge.log')
    if($LASTEXITCODE -ne 0){throw 'Merge fixture generation failed'}
    # Separate copies: suites may rename/delete their own input to test resource release.
    foreach($name in @('regressions','preview','ui')){Copy-Item -LiteralPath $source -Destination (Join-Path $fixtures ($name+'.mkv'))}
    $runs=@(
        @{name='PerformanceChecks';args=@($tools,(Join-Path $output 'performance'))},
        @{name='AlphaChecks';args=@($tools,(Join-Path $output 'alpha'))},
        @{name='Smoke';args=@($tools,(Join-Path $output 'smoke'))},
        @{name='Compatibility';args=@($tools,(Join-Path $output 'compatibility'))},
        @{name='Regressions';args=@($tools,(Join-Path $output 'regressions'),(Join-Path $fixtures 'regressions.mkv'))},
        @{name='PreviewChecks';args=@((Join-Path $output 'preview'),(Join-Path $fixtures 'preview.mkv'),$tools)},
        @{name='UiChecks';args=@((Join-Path $output 'ui'),(Join-Path $fixtures 'ui.mkv'),$tools)},
        @{name='MergeChecks';args=@($tools,(Join-Path $output 'merge'))},
        @{name='MergeUiChecks';args=@($tools,(Join-Path $output 'merge-ui'),$merge)},
        @{name='GlassChecks';args=@((Join-Path $output 'glass'))}
    )
    if($PublishedDirectory){
        # Published DLLs must be validated, not accidentally replaced by project output.
        $copies=@()
        foreach($run in $runs){foreach($suffix in @('.dll','.deps.json','.runtimeconfig.json')){
            $file='Apriconverter.'+$run.name+$suffix
            $copies+=@{source=(Join-Path $root ('tests/Apriconverter.'+$run.name+'/bin/Release/net10.0/'+$file));target=(Join-Path $PublishedDirectory $file)}
        }}
        $copies+=@{source=(Join-Path $root 'tests/Apriconverter.UiChecks/bin/Release/net10.0/Avalonia.Headless.dll');target=(Join-Path $PublishedDirectory 'Avalonia.Headless.dll')}
        foreach($copy in $copies){if(Test-Path -LiteralPath $copy.target){throw ('Refusing to overwrite published file: '+$copy.target)}}
        foreach($copy in $copies){Copy-Item -LiteralPath $copy.source -Destination $copy.target; $temporary+=$copy.target}
        @{coreSha256=(Get-FileHash (Join-Path $PublishedDirectory 'Apriconverter.Core.dll')).Hash.ToLowerInvariant();desktopSha256=(Get-FileHash (Join-Path $PublishedDirectory 'apriconverter.dll')).Hash.ToLowerInvariant();consumer=$PublishedDirectory} | ConvertTo-Json | Set-Content (Join-Path $output 'published-consumer.json')
    }
    $prevEAP = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        foreach($run in $runs){
            $bin=if($PublishedDirectory){$PublishedDirectory}else{Join-Path $root ('tests/Apriconverter.'+$run.name+'/bin/Release/net10.0')}
            $log=Join-Path $output ($run.name+'.log')
            & $DotnetPath (Join-Path $bin ('Apriconverter.'+$run.name+'.dll')) @($run.args) *> $log
            $code=$LASTEXITCODE
            $results+=@{suite=$run.name;exit=$code;passLines=@(Select-String -LiteralPath $log -Pattern '^PASS').Count}
            $results | ConvertTo-Json | Set-Content (Join-Path $output 'summary.json')
            Write-Output ($run.name+' exit='+$code)
        }
    } finally {
        $ErrorActionPreference = $prevEAP
    }
    if(@($results | Where-Object exit -ne 0).Count){throw 'One or more suites failed; inspect summary.json and suite logs'}
    Write-Output ('All suites passed. Results: '+$output)
} finally {
    foreach($file in $temporary){Remove-Item -LiteralPath $file -Force}
    Pop-Location
}
