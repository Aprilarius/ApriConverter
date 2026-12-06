# Testing

The solution contains ten console check programs: PerformanceChecks, AlphaChecks, Smoke, Compatibility, Regressions, PreviewChecks, UiChecks, MergeChecks, MergeUiChecks and GlassChecks.

Run `scripts/Run-Checks.ps1` against both source output and the exact self-contained published directory. Every run uses a fresh results directory and synthetic media. `published-consumer.json` records Core/Desktop SHA256, and `summary.json` records per-suite exits and PASS counts. Avoid packaging while these checks are running.

The 4.0.0 release build passed all ten check suites (`GlassChecks`, `Smoke`, `PerformanceChecks`, `AlphaChecks`, `Compatibility`, `Regressions`, `PreviewChecks`, `MergeChecks`, `MergeUiChecks`, and `UiChecks`, including 5-language `LocalizationUiChecks`) with 0 compiler warnings (`TreatWarningsAsErrors=true`).

Headless screenshots do not establish physical DPI, screen-reader behavior or subjective HDR quality. Hardware and remote-network coverage remain limited to available devices.
