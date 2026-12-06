# Compatibility

Windows 10/11 x64; Avalonia 12.1.5, .NET 10.
Video outputs: MP4/H.264, MP4/HEVC, MP4/AV1, MKV/H.264, full MKV remux, MOV/H.264, AVI/H.264.
Animated outputs: GIF (`palettegen`/`paletteuse`), WebP (`libwebp`), up to 60 seconds.
Audio outputs: MP3, AAC, WAV, FLAC.

Hardware routes (NVIDIA NVENC, AMD AMF, Intel Quick Sync) are supported in both Quality and Target-Size modes and automatically fall back to CPU when unavailable. Two-pass H.264 target size (≤5% overshoot) runs on CPU when `libx264` is selected.

HDR→SDR tone mapping uses CPU zscale/tonemap. Compatible HDR10/HLG/Dolby Vision base layers follow the explicit policy; Profile 5 is blocked with full MKV remux as the alternative. Explicit HDR10 preservation is a verified 10-bit MP4 HEVC/AV1 CPU route.

See docs/KNOWN-ISSUES.md for subtitle, container, hardware and acceptance limits. Runtime dependencies and licenses are listed in THIRD-PARTY.md.
