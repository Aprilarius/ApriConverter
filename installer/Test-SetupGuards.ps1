param(
    [string]$DotnetPath='dotnet',
    [string]$TestScript=(Join-Path $PSScriptRoot 'Test-Setup.ps1'),
    [string]$ResultsDirectory=(Join-Path $PSScriptRoot ('../artifacts/setup-guards-'+[guid]::NewGuid().ToString('N')))
)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$area=[IO.Path]::GetFullPath($ResultsDirectory)
if(!$area.StartsWith((Join-Path $root 'artifacts')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Guard fixture must stay inside workspace artifacts'}
if(Test-Path -LiteralPath $area){throw 'Use a fresh guard results directory'}
New-Item -ItemType Directory $area|Out-Null
$project=Join-Path $area 'fixture';New-Item -ItemType Directory $project|Out-Null
@'
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><AssemblyName>ApriConverterSafetyFixture</AssemblyName><AssemblyTitle>ApriConverter safety fixture</AssemblyTitle><Description>Harmless installer guard fixture</Description></PropertyGroup></Project>
'@|Set-Content (Join-Path $project 'fixture.csproj')
@'
System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "launched.marker"), "This fixture performs no installation or registry changes.");
return 42;
'@|Set-Content (Join-Path $project 'Program.cs')
$payload=Join-Path $area 'payload'
& $DotnetPath publish (Join-Path $project 'fixture.csproj') -c Release -r win-x64 --self-contained true -m:1 -p:UseSharedCompilation=false -o $payload *> (Join-Path $area 'build.log')
if($LASTEXITCODE -ne 0){throw 'Guard fixture build failed'}
$fake=Join-Path $payload 'ApriConverterSafetyFixture.exe'
$marker=Join-Path $payload 'installer-test.marker'
$launched=Join-Path $payload 'launched.marker'
$results=@()
foreach($kind in @('legacy-marker','hash-bound-unmarked-binary','stale-hash')){
 if(Test-Path -LiteralPath $launched){Remove-Item -LiteralPath $launched}
 if($kind -eq 'legacy-marker'){Set-Content -LiteralPath $marker 'InstallerTest=1'}
 else {@{InstallerTest=1;SetupSha256=$(if($kind -eq 'stale-hash'){'0'*64}else{(Get-FileHash $fake).Hash})}|ConvertTo-Json|Set-Content -LiteralPath $marker}
 $rejected=$false;$message=''
 try {& $TestScript -Setup $fake -TestDirectory (Join-Path $area $kind) *> (Join-Path $area ($kind+'.log'))}
 catch {$rejected=$true;$message=$_.Exception.Message}
 $passed=$rejected -and !(Test-Path -LiteralPath $launched) -and $message -match 'marker|InstallerTest|hash|test-build'
 $results+=@{case=$kind;passed=$passed;executedFixture=(Test-Path -LiteralPath $launched);error=$message}
 Write-Output ($(if($passed){'PASS '}else{'FAIL '})+'installer_guard_'+$kind)
}
@{scriptSha256=(Get-FileHash $TestScript).Hash;fixtureSha256=(Get-FileHash $fake).Hash;results=$results}|ConvertTo-Json -Depth 5|Set-Content (Join-Path $area 'results.json')
if(@($results|Where-Object {!$_.passed}).Count){throw 'Installer guard allowed an unmarked or mismatched binary to execute'}
