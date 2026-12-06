# Known limitations

- Multi-clip editing currently has Core groundwork (`MultiClipService`) but no user-facing editor yet.
- The application UI supports ru/en/az/it/de. The NSIS installer supports ru/en/it/de (stock NSIS 3.13 does not bundle Azerbaijani by default). Native-speaker review and complete accessibility acceptance remain ongoing.
- Subtitle editing supports an explicit matrix of codecs/containers. Text conversion requires confirmation; unsupported streams are rejected rather than silently dropped. Burn-in requires an external SRT and CPU re-encoding to SDR; HDR preservation and video starts beyond the supported burn-in offset are rejected.
- MKV remux copies the full file; it does not apply trim, quality or selected-audio settings. Fast trim uses keyframes; precise trim requires re-encoding.
- Cross-container copy can refuse metadata, flags or streams which cannot be represented faithfully. Saving titles does not imply universal container compatibility.
- HDR→SDR uses CPU tone mapping. Dolby Vision Profile 5 is blocked on that route. Explicit HDR10 preservation is limited to the verified MP4 HEVC/AV1 10-bit CPU route.
- Animated GIF and WebP exports are limited to clips up to 60 seconds and intentionally omit audio streams.
- Physical DPI/device variations, other GPU drivers, remote NAS failure and subjective HDR/Telegram evaluation are not covered by headless checks.
- Binary signing and automatic silent updates are not included (update check is read-only via GitHub Releases). The installer is per-user; new installs store data in `%LocalAppData%\ApriConverter`, while portable copies keep `data/` beside the executable.
