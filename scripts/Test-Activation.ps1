param(
    [Parameter(Mandatory)][string]$SourceMedia,
    [string]$PublishedDirectory=(Join-Path $PSScriptRoot '../artifacts/win-x64'),
    [string]$ResultsDirectory=(Join-Path $PSScriptRoot ('../artifacts/activation-'+[guid]::NewGuid().ToString('N')))
)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$output=[IO.Path]::GetFullPath($ResultsDirectory)
$payload=[IO.Path]::GetFullPath($PublishedDirectory)
$artifactsPrefix=Join-Path $root 'artifacts/'
if(-not $output.StartsWith($artifactsPrefix,[StringComparison]::OrdinalIgnoreCase)){throw 'Activation test must stay inside workspace artifacts'}
if(Test-Path -LiteralPath $output){throw 'Use a new results directory'}
if(-not(Test-Path -LiteralPath (Join-Path $payload 'apriconverter.exe'))){throw 'Publish application first'}
if(Test-Path -LiteralPath (Join-Path $payload 'data')){throw 'Use a published payload without existing user/test data'}
New-Item -ItemType Directory -Path $output | Out-Null
$app=Join-Path $output 'app'
Copy-Item -LiteralPath $payload -Destination $app -Recurse
$inputFolder=Join-Path $output 'Тест & ; папка'
New-Item -ItemType Directory -Path $inputFolder | Out-Null
$initial=Join-Path $output 'Первый & ; файл.mkv'
Copy-Item -LiteralPath $SourceMedia -Destination $initial
foreach($name in @('Второй.mkv','Третий.mkv')){Copy-Item -LiteralPath $SourceMedia -Destination (Join-Path $inputFolder $name)}
$checks=[Collections.Generic.List[string]]::new()
$children=[Collections.Generic.List[Diagnostics.Process]]::new()
$primary=$null; $failure=$null
function Check([bool]$condition,[string]$name){if(-not $condition){throw $name};$checks.Add($name);Write-Output "PASS $name"}
function Launch([string[]]$launchPaths){
    $start=[Diagnostics.ProcessStartInfo]::new((Join-Path $app 'apriconverter.exe'))
    $start.UseShellExecute=$false; $start.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden
    $start.WorkingDirectory=$output
    foreach($launchPath in $launchPaths){$start.ArgumentList.Add($launchPath)}
    $process=[Diagnostics.Process]::Start($start); $children.Add($process); return $process
}
function QueueRows {
    try {
        $snapshot=Get-Content -LiteralPath (Join-Path $app 'data/queue.json') -Raw | ConvertFrom-Json
        return @($snapshot.Files)
    } catch { return @() }
}
function WaitForCount([int]$expected){
    $deadline=[DateTime]::UtcNow.AddSeconds(30)
    while([DateTime]::UtcNow -lt $deadline){
        if($primary.HasExited){throw 'Primary application exited unexpectedly'}
        if(@(QueueRows).Count -eq $expected){return $true}
        Start-Sleep -Milliseconds 100
    }
    return $false
}
function Forward([string[]]$launchPaths,[string]$caseName){
    $secondary=Launch $launchPaths
    if(-not $secondary.WaitForExit(10000)){throw 'Secondary did not exit after handoff'}
    Check ($secondary.ExitCode -eq 0 -and -not $primary.HasExited) ($caseName+'_secondary_exits_zero_primary_stays_alive')
}
try {
    $primary=Launch @([IO.Path]::GetFileName($initial))
    Check (WaitForCount 1) 'initial_relative_file_imported'
    Forward -launchPaths @('--import',[IO.Path]::GetFileName($inputFolder)) -caseName 'folder'
    Check (WaitForCount 3) 'second_launch_folder_imported_into_first_process'
    Forward -launchPaths @() -caseName 'focus'
    Check (@(QueueRows).Count -eq 3) 'focus_only_launch_preserves_queue'
    Forward -launchPaths @($initial) -caseName 'duplicate'
    Check (WaitForCount 3) 'repeated_source_not_duplicated'
    Check (@(QueueRows | Where-Object ResultPath).Count -eq 0) 'activation_does_not_start_conversion'
} catch { $failure=$_.Exception.Message }
finally {
    if($primary -and -not $primary.HasExited){
        $closed=$primary.CloseMainWindow()
        if(-not $closed -or -not $primary.WaitForExit(10000)){
            $primary.Kill($true); $primary.WaitForExit()
            if(-not $failure){$failure='Primary did not close gracefully'}
        }
        elseif($primary.ExitCode -ne 0 -and -not $failure){$failure='Primary returned nonzero on graceful close'}
    }
    foreach($child in $children){
        if(-not $child.HasExited){$child.Kill($true);$child.WaitForExit()}
        $child.Dispose()
    }
    @{passed=(-not $failure);checks=@($checks.ToArray());failure=$failure;applicationDirectory=$app} |
        ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $output 'activation.json')
}
if($failure){throw $failure}
