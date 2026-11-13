param([string]$DotnetPath='dotnet', [switch]$Publish)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Push-Location $root
try {
    & $DotnetPath build ApriConverter.slnx -c Release -m:1 -p:UseSharedCompilation=false
    if($LASTEXITCODE -ne 0){throw 'Solution build failed'}
    if($Publish){
        & $DotnetPath publish src/Apriconverter.Desktop/Apriconverter.Desktop.csproj -c Release -r win-x64 --self-contained true -m:1 -p:UseSharedCompilation=false -p:PublishSingleFile=false -o artifacts/win-x64
        if($LASTEXITCODE -ne 0){throw 'Publish failed'}
    }
} finally {Pop-Location}
