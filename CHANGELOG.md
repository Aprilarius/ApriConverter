# Changelog

## 2.8.0

- Avalonia desktop application for Windows x64, with five UI languages and dark/light themes.
- Conversion/compression, file profiles, queue/preview, trim, audio-language selection, audio pruning, subtitle extraction/attachment/burn-in and the supported HDR routes.
- Validate downloaded MP4/MOV before final publication; reject invalid or fragmented outputs without overwriting existing results.
- Preserve and verify custom video/audio/subtitle titles across supported MKV/MP4 routes; read metadata tag names independently of case.
- Correct SRT validation when video begins later than the container timeline, while retaining rejection beyond the actual video end.
- Mark external SRT as required for burn-in and disable analysis/sample actions for empty input.
- Verify full static HDR10 records on copied subtitle/cut routes.
- Keep Schema1, format indices0..10, explicit profile application, owned staging/process cancellation and no-overwrite publication.

This version replaces the previous WPF application in the repository. Upscaling is not included. Multi-clip UI, queue-wide summary, installer localization and full accessibility acceptance remain unfinished.
