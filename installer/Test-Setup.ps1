param([Parameter(Mandatory)][string]$Setup, [string]$TestDirectory=(Join-Path $PSScriptRoot '../artifacts/installer-tests'))
$ErrorActionPreference='Stop'
$Setup=(Resolve-Path -LiteralPath $Setup).Path
$base=[IO.Path]::GetFullPath($TestDirectory)
New-Item -ItemType Directory -Force $base | Out-Null
$target=Join-Path $base ('Тест папка & ; '+[Guid]::NewGuid().ToString('N').Substring(0,8))
if(-not $target.StartsWith($base+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Test target escaped workspace'}
$reg='HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ApriConverterNSISTest'
# This script is exclusively for a build compiled with -InstallerTest.
$markerPath=Join-Path (Split-Path $Setup) 'installer-test.marker'
if(-not(Test-Path -LiteralPath $markerPath)){throw 'Missing isolated test-build marker; refusing to touch production installation'}
try {$marker=Get-Content -LiteralPath $markerPath -Raw|ConvertFrom-Json}
catch {throw 'Invalid InstallerTest marker; rebuild with -InstallerTest'}
if($marker.InstallerTest -ne 1 -or $marker.SetupSha256 -ne (Get-FileHash -LiteralPath $Setup).Hash){throw 'InstallerTest marker hash does not match setup binary'}
if((Get-Item -LiteralPath $Setup).VersionInfo.FileDescription -notlike '*ApriConverter*InstallerTest*'){throw 'Binary is not marked InstallerTest; refusing to touch production installation'}
$checks=[Collections.Generic.List[string]]::new()
function Check([bool]$Condition,[string]$Name){if(-not $Condition){throw $Name};$checks.Add($Name);Write-Output "PASS $Name"}
function Install([string]$Folder){
    $arguments=@('/S','/NOICONS'); if($Folder){$arguments+='/D='+$Folder}
    $p=Start-Process -FilePath $Setup -ArgumentList $arguments -WindowStyle Hidden -PassThru -Wait
    return $p.ExitCode
}
Check ((Install $target) -eq 0) 'install_exit_zero'
Check (Test-Path -LiteralPath (Join-Path $target 'apriconverter.exe')) 'unicode_space_ampersand_path_contains_app'
Check (Test-Path -LiteralPath (Join-Path $target 'libvlc/win-x64/libvlc.dll')) 'native_vlc_included'
$manifest=Get-Content -LiteralPath (Join-Path (Split-Path $Setup) 'generated/payload.json') -Raw | ConvertFrom-Json
foreach($entry in $manifest){
    $installed=Join-Path $target $entry.path
    if(-not(Test-Path -LiteralPath $installed) -or (Get-FileHash -LiteralPath $installed).Hash.ToLowerInvariant() -ne $entry.sha256){throw ('Payload hash mismatch: '+$entry.path)}
}
Check $true 'all_installed_payload_hashes_match_build_manifest'
Check ((Get-ItemProperty -LiteralPath $reg).InstallLocation -eq $target) 'uninstall_registration_points_to_test_folder'
$ini=Get-Content -LiteralPath (Join-Path $target 'apri-install.ini') -Raw
Check ($ini -notmatch 'StartMenu=1|Desktop=1') 'noicons_creates_no_shortcut_ownership'
Check (-not(Test-Path -LiteralPath (Join-Path $target 'licenses/InnoCallback-LICENSE.md'))) 'old_skin_dependencies_excluded'
New-Item -ItemType Directory -Force (Join-Path $target 'data') | Out-Null
Set-Content -LiteralPath (Join-Path $target 'data/keep.json') '{"preserve":true}'
Set-Content -LiteralPath (Join-Path $target 'my-notes.txt') 'User-owned test file'
Check ((Install '') -eq 0) 'reinstall_restores_saved_directory'
Check (Test-Path -LiteralPath (Join-Path $target 'data/keep.json')) 'reinstall_preserves_user_data'
$other=Join-Path $base ('other-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
Check ((Install $other) -ne 0) 'second_install_directory_rejected_while_registered'
Check ((Get-ItemProperty -LiteralPath $reg).InstallLocation -eq $target) 'rejected_directory_change_preserves_registration'
$clone=Join-Path $base ('clone-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Force $clone | Out-Null
Copy-Item -LiteralPath (Join-Path $target 'Uninstall.exe') -Destination $clone
Copy-Item -LiteralPath (Join-Path $target 'apri-install.ini') -Destination $clone
$copied=Start-Process -FilePath (Join-Path $clone 'Uninstall.exe') -ArgumentList '/S',('_?='+$clone) -WindowStyle Hidden -PassThru -Wait
Check ($copied.ExitCode -ne 0 -and (Get-ItemProperty -LiteralPath $reg).InstallLocation -eq $target) 'copied_uninstaller_cannot_remove_registered_installation'
$blocked=Join-Path $base ('occupied-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Force $blocked | Out-Null
Set-Content -LiteralPath (Join-Path $blocked 'do-not-touch.txt') 'Unrelated file'
Check ((Install $blocked) -ne 0) 'nonempty_foreign_folder_rejected'
Check (-not(Test-Path -LiteralPath (Join-Path $blocked 'apriconverter.exe'))) 'foreign_folder_not_modified_by_install'
$mutex=[Threading.Mutex]::new($false,'Local\apriconverter.preview.running')
try {
    Check ((Install $target) -ne 0) 'running_app_mutex_blocks_setup'
    $p=Start-Process -FilePath (Join-Path $target 'Uninstall.exe') -ArgumentList '/S',('_?='+$target) -WindowStyle Hidden -PassThru -Wait
    Check ($p.ExitCode -ne 0) 'running_app_mutex_blocks_uninstall'
    Check (Test-Path -LiteralPath (Join-Path $target 'apriconverter.exe')) 'blocked_uninstall_preserves_app'
} finally {$mutex.Dispose()}
$p=Start-Process -FilePath (Join-Path $target 'Uninstall.exe') -ArgumentList '/S' -WindowStyle Hidden -PassThru -Wait
$deadline=[DateTime]::UtcNow.AddSeconds(45)
while((Test-Path -LiteralPath $reg) -and [DateTime]::UtcNow -lt $deadline){Start-Sleep -Milliseconds 250}
Check (-not(Test-Path -LiteralPath $reg)) 'uninstall_registration_removed'
Check (-not(Test-Path -LiteralPath (Join-Path $target 'apriconverter.exe'))) 'uninstall_removes_app'
Check (Test-Path -LiteralPath (Join-Path $target 'data/keep.json')) 'uninstall_preserves_settings'
Check (Test-Path -LiteralPath (Join-Path $target 'my-notes.txt')) 'uninstall_preserves_unrelated_file'
Check (Test-Path -LiteralPath (Join-Path $target 'apri-install.ini')) 'remaining_data_keeps_ownership_marker'
Check ((Install $target) -eq 0) 'reinstall_after_uninstall_reuses_preserved_settings_folder'
$p=Start-Process -FilePath (Join-Path $target 'Uninstall.exe') -ArgumentList '/S' -WindowStyle Hidden -PassThru -Wait
$deadline=[DateTime]::UtcNow.AddSeconds(45)
while((Test-Path -LiteralPath $reg) -and [DateTime]::UtcNow -lt $deadline){Start-Sleep -Milliseconds 250}
Check (-not(Test-Path -LiteralPath $reg)) 'final_test_registration_removed'
@{passed=$checks.Count;checks=@($checks);target=$target;scriptSha256=(Get-FileHash (Join-Path $PSScriptRoot 'apriconverter.nsi')).Hash.ToLowerInvariant();setupSha256=(Get-FileHash -LiteralPath $Setup).Hash.ToLowerInvariant()} | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $base 'test-results.json')

