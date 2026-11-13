# Known limitations

- Multi-clip editing currently has Core groundwork but no user-facing editor; a queue-wide execution summary is not implemented.
- The application UI supports ru/en/az/it/de. The stock NSIS installer currently uses Russian. Native-speaker review and complete accessibility acceptance are unfinished.
- Subtitle editing supports an explicit matrix of codecs/containers. Text conversion requires confirmation; unsupported streams are rejected rather than silently dropped. Burn-in requires an external SRT and CPU re-encoding to SDR; HDR preservation and video starts beyond the supported burn-in offset are rejected.
- MKV remux copies the full file; it does not apply trim, quality or selected-audio settings. Fast trim uses keyframes; precise trim requires re-encoding.
- Cross-container copy can refuse metadata, flags or streams which cannot be represented faithfully. Saving titles does not imply universal container compatibility.
- HDR→SDR uses CPU tone mapping. Dolby Vision Profile 5 is blocked on that route. Explicit HDR10 preservation is limited to the supported MP4 HEVC/AV1 10-bit CPU route.
- Physical DPI/device variations, other GPU drivers, remote NAS failure and subjective HDR/Telegram evaluation are not covered by headless checks.
- Automatic updates, signing, file associations and a user-facing partial-output recovery editor are not included. The installer is per-user; data is stored beside the executable.

Confirmed 2.8.0 fixes: final download validation, cross-container track-title handling, SRT end-time validation for delayed video, and the required-SRT burn-in field. Passing automated tests is not a guarantee that every possible input is error-free.
