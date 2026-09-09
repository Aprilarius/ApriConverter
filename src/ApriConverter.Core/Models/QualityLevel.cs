namespace ApriConverter.Core.Models;

/// <summary>The simple quality control (Movavi/Wondershare-style: a Low/Medium/High/Original
/// segmented choice instead of a raw kbps slider). Custom means the user has manually touched
/// the exact-kbps slider, the target-size fields, or the bitrate/size mode switch — it is never
/// picked directly, only arrived at.</summary>
public enum QualityLevel { Low, Medium, High, Original, Custom }
