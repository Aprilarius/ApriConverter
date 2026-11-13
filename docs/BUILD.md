# Building ApriConverter

Requirements: Windows x64, .NET SDK 10.0.403 (global.json), PowerShell and NSIS 3.13 for the installer. Restore NuGet packages normally; do not disable vulnerability auditing to hide restore errors.

```powershell
./scripts/Restore-Tools.ps1
./scripts/Build.ps1
./scripts/Run-Checks.ps1 -SkipBuild
./scripts/Build.ps1 -Publish
./scripts/Run-Checks.ps1 -SkipBuild -PublishedDirectory ./artifacts/win-x64 -ToolsDirectory ./artifacts/win-x64/tools
```

Pass -DotnetPath when the SDK executable is not on PATH. Runtime tools are pinned by SHA256 in Restore-Tools.ps1; do not replace them with arbitrary latest binaries. The SDK and NSIS compiler are development tools and are not bundled into the application.

The Release build uses PathMap to avoid embedding the build machine's personal source paths in debug metadata. Keep the project directory structure intact. Runtime tools live in tools/, and fonts/licenses/libVLC are copied by the project. Never publish with --no-build: native VLC assets must be included.

Ten console check suites are required; dotnet test alone does not run them. After published checks, archive only their test-created data before native activation or packaging. Never move an existing user's data directory. Temporary test runners must be removed before packaging.

Installer commands and the hash-bound isolated test are documented in [INSTALLER-NSIS](INSTALLER-NSIS.md). Do not commit tools, bin, obj, artifacts, .build, data, release archives, private media or credentials.
