# Testing

The solution contains ten console check programs: PerformanceChecks, AlphaChecks, Smoke, Compatibility, Regressions, PreviewChecks, UiChecks, MergeChecks, MergeUiChecks and GlassChecks.

Run scripts/Run-Checks.ps1 against both source output and the exact self-contained published directory. Every run uses a fresh results directory and synthetic media. Published-consumer.json records Core/Desktop SHA256, and summary.json records per-suite exits and PASS counts. Avoid packaging while these checks are running.

The functional 2.8.0 baseline passed 884 checks in each run, 24 isolated NSIS checks, eight native activation checks and a manifest-bound technical packaging gate. These are historical observations for those exact binaries. A rebuild, including a public packaging change, needs its own result set and binary hashes.

New regression tests cover invalid/fragmented downloads before final publication, Unicode track titles across containers, delayed video/SRT timelines, safe failure beyond the real video end, collision/ cancellation preservation and mandatory SRT UI states.

Headless screenshots do not establish physical DPI, screen-reader behavior or subjective HDR quality. Native startup tests do not establish every editor interaction. Hardware and remote-network coverage remain limited to available devices.
