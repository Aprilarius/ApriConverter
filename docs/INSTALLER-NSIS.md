# ApriConverter NSIS installer

Only standard NSIS Modern UI2 3.13 is used. Installations are per-user. Existing user data and unrelated files are retained; a registered install cannot be silently relocated to another directory. The working installation must not be used for tests.

```powershell
./installer/Build-Setup.ps1 -MakensisPath 'C:/tools/nsis/makensis.exe' -PayloadDirectory ./artifacts/win-x64 -OutputDirectory ./artifacts/setup-test -SkipPublish -InstallerTest
./installer/Test-Setup.ps1 -Setup ./artifacts/setup-test/ApriConverter-setup-2.8.0-nsis-win-x64.exe
./installer/Build-Setup.ps1 -MakensisPath 'C:/tools/nsis/makensis.exe' -PayloadDirectory ./artifacts/win-x64 -OutputDirectory ./artifacts/setup -SkipPublish
```

Test-Setup must run only on the isolated InstallerTest binary, never the production installer. It validates installer-test.marker against the exact setup SHA256, uses separate registry keys and tests install/reinstall/uninstall behavior in its own folder. Build-Setup refuses to overwrite an existing installer or package temporary test runners. Packaging follows completed published checks, not parallel execution.

Generated payload.json records exact filenames, sizes and hashes. Production and InstallerTest payload manifests must match. Do not package user data, PDB files or check runners. Complete third-party source/license obligations before publicly distributing bundled native binaries.
