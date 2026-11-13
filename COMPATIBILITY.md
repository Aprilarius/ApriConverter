# Compatibility

Windows10/11 x64; Avalonia12.1.5, .NET10. Video outputs: MP4/H.264, MP4/HEVC, MP4/AV1, MKV/H.264, full MKV remux, MOV/H.264, AVI/H.264. Audio outputs: MP3, AAC, WAV, FLAC. Hardware routes depend on the device/driver and can fall back to CPU. Target-size H.264 and quality HEVC/AV1 use CPU where required by the pipeline.

HDR→SDR tone mapping uses CPU zscale/tonemap. Compatible HDR10/HLG/Dolby Vision base layers follow the explicit policy; Profile5 is blocked with full MKV remux as the alternative. HDR10 preservation is an explicit MP4 HEVC/AV1 10-bit CPU route, not general GPU HDR support.

See docs/KNOWN-ISSUES.md for subtitle, container, hardware and acceptance limits. Runtime dependencies and licenses are listed in THIRD-PARTY.md.
