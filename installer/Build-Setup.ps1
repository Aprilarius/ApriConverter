param(
    [string]$MakensisPath = 'makensis.exe',
    [string]$DotnetPath = 'dotnet',
    [string]$PayloadDirectory = (Join-Path $PSScriptRoot '../artifacts/win-x64'),
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../artifacts/setup'),
    [switch]$SkipPublish,
    [switch]$InstallerTest
)
$ErrorActionPreference='Stop'
$project=Join-Path $PSScriptRoot '../src/Apriconverter.Desktop/Apriconverter.Desktop.csproj'
$version=([xml](Get-Content -LiteralPath $project -Raw)).SelectSingleNode('//PropertyGroup/Version').InnerText.Trim()
$displayVersion=([xml](Get-Content -LiteralPath $project -Raw)).SelectSingleNode('//PropertyGroup/ApplicationDisplayVersion').InnerText.Trim()
$fileVersion=([xml](Get-Content -LiteralPath $project -Raw)).SelectSingleNode('//PropertyGroup/FileVersion').InnerText.Trim()
$payload=[IO.Path]::GetFullPath($PayloadDirectory)
$output=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $payload){
    $testRunners=@(Get-ChildItem -LiteralPath $payload -File|Where-Object {$_.Name -eq 'Avalonia.Headless.dll' -or $_.Name -match '^Apriconverter\.(PerformanceChecks|AlphaChecks|Smoke|Compatibility|Regressions|PreviewChecks|UiChecks|MergeChecks|MergeUiChecks|GlassChecks)\.'})
    if($testRunners.Count){throw 'Published test runners are present; finish Run-Checks/Run-Stress before packaging'}
}
if(Test-Path -LiteralPath (Join-Path $output "ApriConverter-setup-$version-nsis-win-x64.exe")){throw 'Refusing to overwrite an existing installer; choose a fresh OutputDirectory'}
New-Item -ItemType Directory -Force $output | Out-Null
$markerPath=Join-Path $output 'installer-test.marker'
if(Test-Path -LiteralPath $markerPath){Remove-Item -LiteralPath $markerPath}
if(-not $SkipPublish){
    & $DotnetPath publish $project -c Release -r win-x64 --self-contained true -m:1 -p:UseSharedCompilation=false -p:PublishSingleFile=false -o $payload
    if($LASTEXITCODE -ne 0){throw 'dotnet publish failed'}
}
$exe=Join-Path $payload 'apriconverter.exe'
if(-not(Test-Path -LiteralPath $exe)){throw 'Missing published application'}
if((Get-Item -LiteralPath $exe).VersionInfo.ProductVersion.Trim().Split('+')[0] -ne $version){throw 'Payload/source version mismatch'}
foreach($file in @('tools/ffmpeg.exe','tools/ffprobe.exe','tools/yt-dlp.exe','tools/deno.exe','libvlc/win-x64/libvlc.dll','libvlc/win-x64/libvlccore.dll','libvlc/win-x64/plugins/codec/libavcodec_plugin.dll','libvlc/win-x64/plugins/demux/libmp4_plugin.dll')){
    if(-not(Test-Path -LiteralPath (Join-Path $payload $file))){throw "Incomplete payload: $file"}
}
foreach($name in @('README.md','THIRD-PARTY.md','COMPATIBILITY.md')){
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "../$name") -Destination $payload
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../licenses') -Destination $payload -Recurse -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../docs/INSTALLER-NSIS.md') -Destination $payload

function Get-RelativePathCompat([string]$RelativeBase, [string]$Path) {
    $RelativeBase = [IO.Path]::GetFullPath($RelativeBase).TrimEnd('\', '/')
    $Path = [IO.Path]::GetFullPath($Path)
    if ($Path.StartsWith($RelativeBase, [StringComparison]::OrdinalIgnoreCase)) {
        return $Path.Substring($RelativeBase.Length).TrimStart('\', '/')
    }
    return [IO.Path]::GetFileName($Path)
}
function Escape-Nsis([string]$Value){$Value.Replace('$','$$').Replace('"','$\"')}
$generated=Join-Path $output 'generated'
New-Item -ItemType Directory -Force $generated | Out-Null
$files=@(Get-ChildItem -LiteralPath $payload -Recurse -File | Where-Object {
    $relative=Get-RelativePathCompat $payload $_.FullName
    $relative -notmatch '^data[\\/]' -and $_.Extension -ne '.pdb' -and
    $relative -notmatch '^docs[\\/]' -and
    $_.Name -notin @('Installer-Template-Unlicense.txt','InnoCallback-LICENSE.md')
} | Sort-Object FullName)
if($files.Count -eq 0){throw 'Empty payload'}
$install=[Collections.Generic.List[string]]::new()
$uninstall=[Collections.Generic.List[string]]::new()
$uninstall.Add('ClearErrors')
$previous=$null
$directories=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach($file in $files){
    $relative=(Get-RelativePathCompat $payload $file.FullName).Replace('/','\')
    $directory=[IO.Path]::GetDirectoryName($relative)
    if($directory -ne $previous){
        $target=if($directory){'$INSTDIR\'+(Escape-Nsis $directory)}else{'$INSTDIR'}
        $install.Add('SetOutPath "'+$target+'"'); $previous=$directory
    }
    $install.Add('File "'+(Escape-Nsis $file.FullName)+'"')
    $uninstall.Add('Delete "$INSTDIR\'+(Escape-Nsis $relative)+'"')
    while($directory){$null=$directories.Add($directory);$directory=[IO.Path]::GetDirectoryName($directory)}
}
$uninstall.Add(@'
${If} ${Errors}
  MessageBox MB_OK|MB_ICONEXCLAMATION "Некоторые файлы заняты. Закройте использующие их программы и повторите удаление." /SD IDOK
  SetErrorLevel 1
  Abort
${EndIf}
'@)
foreach($directory in ($directories | Sort-Object Length -Descending)){
    # No recursive delete: leave user files and runtime data in place.
    $uninstall.Add('RMDir "$INSTDIR\'+(Escape-Nsis $directory)+'"')
}
[IO.File]::WriteAllLines((Join-Path $generated 'install-files.nsh'),$install,[Text.UTF8Encoding]::new($true))
[IO.File]::WriteAllLines((Join-Path $generated 'uninstall-files.nsh'),$uninstall,[Text.UTF8Encoding]::new($true))
$manifest=$files | ForEach-Object {@{path=(Get-RelativePathCompat $payload $_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()}}
$manifest | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $generated 'payload.json')
$size=[Math]::Ceiling(($files | Measure-Object Length -Sum).Sum/1024)
$arguments=@('/V3','/INPUTCHARSET','UTF8',"/DAppVersion=$version","/DAppDisplayVersion=$displayVersion","/DAppFileVersion=$fileVersion","/DGeneratedDir=$generated","/DSetupOutputDir=$output","/DInstalledSizeKB=$size")
if($InstallerTest){$arguments+='/DInstallerTest=1'}
& $MakensisPath @arguments (Join-Path $PSScriptRoot 'apriconverter.nsi')
if($LASTEXITCODE -ne 0){throw "NSIS compilation failed ($LASTEXITCODE)"}
if($InstallerTest){@{InstallerTest=1;SetupSha256=(Get-FileHash -LiteralPath (Join-Path $output "ApriConverter-setup-$version-nsis-win-x64.exe")).Hash.ToLowerInvariant()}|ConvertTo-Json|Set-Content -LiteralPath $markerPath}
Get-FileHash -LiteralPath (Join-Path $output "ApriConverter-setup-$version-nsis-win-x64.exe")
