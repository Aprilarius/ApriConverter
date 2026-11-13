param(
    [Parameter(Mandatory)][string]$PayloadDirectory,
    [Parameter(Mandatory)][string]$SourceResults,
    [Parameter(Mandatory)][string]$PublishedResults,
    [Parameter(Mandatory)][string]$InstallerTestResults,
    [Parameter(Mandatory)][string]$InstallerTestSetup,
    [Parameter(Mandatory)][string]$InstallerTestManifest,
    [Parameter(Mandatory)][string]$CandidateManifest,
    [Parameter(Mandatory)][string]$CandidateSetup,
    [string]$ResultsDirectory=(Join-Path $PSScriptRoot ('../artifacts/release-gate-'+[guid]::NewGuid().ToString('N')))
)
$ErrorActionPreference='Stop'
$project=Join-Path $PSScriptRoot '../src/Apriconverter.Desktop/Apriconverter.Desktop.csproj'
$xml=[xml](Get-Content -LiteralPath $project -Raw)
$version=$xml.SelectSingleNode('//PropertyGroup/Version').InnerText
$fileVersion=$version+'.0'
$checks=[Collections.Generic.List[string]]::new()
function Check([bool]$value,[string]$name){if(!$value){throw "Release gate failed: $name"};$checks.Add($name)}
function Read-Json([string]$path){Get-Content -LiteralPath $path -Raw|ConvertFrom-Json}
Check (!(Test-Path -LiteralPath $ResultsDirectory)) 'fresh result directory'
foreach($name in @('AssemblyVersion','FileVersion')){Check ($xml.SelectSingleNode('//PropertyGroup/'+$name).InnerText -eq $fileVersion) ('source '+$name)}
Check ($xml.SelectSingleNode('//PropertyGroup/ApplicationDisplayVersion').InnerText -eq $version) 'display version'
$app=Join-Path $PayloadDirectory 'apriconverter.exe'
$desktop=Join-Path $PayloadDirectory 'apriconverter.dll'
$core=Join-Path $PayloadDirectory 'Apriconverter.Core.dll'
Check ((Get-Item -LiteralPath $app).VersionInfo.FileVersion -eq $fileVersion) 'published EXE version'
Check ([Reflection.AssemblyName]::GetAssemblyName((Resolve-Path -LiteralPath $desktop).Path).Version.ToString() -eq $fileVersion) 'published assembly version'
$consumer=Read-Json (Join-Path $PublishedResults 'published-consumer.json')
Check ($consumer.coreSha256 -eq (Get-FileHash -LiteralPath $core).Hash -and $consumer.desktopSha256 -eq (Get-FileHash -LiteralPath $desktop).Hash) 'exact tested published DLLs'
$expected=@('PerformanceChecks','AlphaChecks','Smoke','Compatibility','Regressions','PreviewChecks','UiChecks','MergeChecks','MergeUiChecks','GlassChecks')
foreach($area in @($SourceResults,$PublishedResults)){
 $summary=@(Read-Json (Join-Path $area 'summary.json'))
 Check ($summary.Count -eq 10 -and @($summary.suite|Sort-Object -Unique).Count -eq 10 -and @($expected|Where-Object {$_ -notin $summary.suite}).Count -eq 0) ('all 10 suites '+$area)
 Check (@($summary|Where-Object {$_.exit -ne 0 -or $_.passLines -le 0}).Count -eq 0) ('successful nonempty suites '+$area)
}
$test=Read-Json $InstallerTestResults
Check ($test.passed -eq 24) 'isolated InstallerTest 24'
$testSetup=Get-Item -LiteralPath $InstallerTestSetup
$marker=Read-Json (Join-Path $testSetup.DirectoryName 'installer-test.marker')
Check ($testSetup.VersionInfo.FileVersion -eq $fileVersion -and $testSetup.VersionInfo.FileDescription -like '*InstallerTest*' -and $marker.InstallerTest -eq 1 -and $marker.SetupSha256 -eq $test.setupSha256 -and (Get-FileHash -LiteralPath $InstallerTestSetup).Hash -eq $test.setupSha256) 'exact tested isolated setup'
$setup=Get-Item -LiteralPath $CandidateSetup
Check ($setup.VersionInfo.FileVersion -eq $fileVersion -and $setup.VersionInfo.FileDescription -notlike '*InstallerTest*') 'candidate setup version and production identity'
$reference=@(Read-Json $InstallerTestManifest)
$candidate=@(Read-Json $CandidateManifest)
Check ($reference.Count -gt 0 -and $candidate.Count -eq $reference.Count -and @($reference.path|Sort-Object -Unique).Count -eq $reference.Count -and @($candidate.path|Sort-Object -Unique).Count -eq $candidate.Count) 'manifest counts and unique paths'
$prefix=[IO.Path]::GetFullPath($PayloadDirectory).TrimEnd('\','/')+[IO.Path]::DirectorySeparatorChar
foreach($entry in $candidate){
 $other=@($reference|Where-Object path -eq $entry.path)
 Check ($other.Count -eq 1 -and $entry.bytes -eq $other[0].bytes -and $entry.sha256 -eq $other[0].sha256) ('tested payload '+$entry.path)
 Check ($entry.path -notmatch '(^|[\\/])(data|bin|obj|\.build)([\\/]|$)|Checks|Regressions|Headless|\.pdb$') ('clean payload '+$entry.path)
 $file=[IO.Path]::GetFullPath((Join-Path $PayloadDirectory $entry.path))
 Check ($file.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)) ('contained path '+$entry.path)
 Check ((Get-Item -LiteralPath $file).Length -eq $entry.bytes -and (Get-FileHash -LiteralPath $file).Hash -eq $entry.sha256) ('payload identity '+$entry.path)
}
foreach($name in @('Avalonia-LICENSE.txt','CommunityToolkit-LICENSE.txt','MicroCom-LICENSE.txt','Tmds.DBus-LICENSE.txt','Inter-OFL.txt','HarfBuzzSharp-LICENSE.txt','NativeNotices/ANGLE-LICENSE.txt','NativeNotices/SkiaSharp-THIRD-PARTY-NOTICES.txt','NativeNotices/HarfBuzzSharp-THIRD-PARTY-NOTICES.txt','DotNet/LICENSE.TXT','DotNet/THIRD-PARTY-NOTICES.TXT')){Check (('licenses/'+$name) -in $candidate.path) ('notice '+$name)}
Check ('libvlc/win-x64/plugins/codec/libavcodec_plugin.dll' -in $candidate.path -and 'tools/ffmpeg.exe' -in $candidate.path) 'offline native dependencies'
New-Item -ItemType Directory -Path $ResultsDirectory|Out-Null
@{version=$version;fileVersion=$fileVersion;passed=$checks.Count;checks=$checks;candidateSetupSha256=(Get-FileHash -LiteralPath $CandidateSetup).Hash;coreSha256=$consumer.coreSha256;desktopSha256=$consumer.desktopSha256;technicalGatePassed=$true;publicReleaseApproved=$false}|ConvertTo-Json -Depth 4|Set-Content (Join-Path $ResultsDirectory 'release-gate.json')
Write-Output "PASS technical release gate: $($checks.Count) assertions; public release is a separate decision"
