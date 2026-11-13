using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace Apriconverter.Desktop;

/// <summary>One stroke system for every action; independent of installed symbol fonts.</summary>
public sealed class AppIcon : TemplatedControl
{
    public static readonly StyledProperty<string> KindProperty = AvaloniaProperty.Register<AppIcon, string>(nameof(Kind), "sliders");
    public string Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    private static readonly Dictionary<string, Geometry> Icons = new(StringComparer.Ordinal);
    private static Geometry G(string data) => Geometry.Parse(data);
    static AppIcon() {
        AffectsRender<AppIcon>(KindProperty, ForegroundProperty);
        Icons["plus"] = G("M12 4V20 M4 12H20");
        Icons["convert"] = G("M4 7H20 M16 3L20 7L16 11 M20 17H4 M8 13L4 17L8 21");
        Icons["compress"] = G("M3 8V3H8 M3 3L9 9 M21 8V3H16 M21 3L15 9 M3 16V21H8 M3 21L9 15 M21 16V21H16 M21 21L15 15");
        Icons["upload"] = G("M7 18H5A4 4 0 0 1 4 10A7 7 0 0 1 18 8A5 5 0 0 1 20 18H17 M12 21V10 M8 14L12 10L16 14");
        Icons["download"] = G("M12 3V16 M7 11L12 16L17 11 M4 16V21H20V16");
        Icons["history"] = G("M4 5V10H9 M4 10A8.3 8.3 0 1 1 4.9 17 M12 7V12L15 14");
        Icons["settings"] = G("M9 3H15L16 6L19 7L21 10L19 13L19 16L16 18L15 21H9L8 18L5 17L3 14L5 11V8L8 6Z M15 12A3 3 0 1 1 9 12A3 3 0 1 1 15 12");
        Icons["sliders"] = G("M3 6H8 M12 6H21 M3 12H14 M18 12H21 M3 18H6 M10 18H21 M8 3V9H12V3Z M14 9V15H18V9Z M6 15V21H10V15Z");
        Icons["play"] = G("M8 4L21 12L8 20Z");
        Icons["pause"] = G("M7 4H10V20H7Z M15 4H18V20H15Z");
        Icons["stop"] = G("M5 5H19V19H5Z");
        Icons["scissors"] = G("M8 7A3 3 0 1 1 2 7A3 3 0 1 1 8 7 M8 17A3 3 0 1 1 2 17A3 3 0 1 1 8 17 M8 8L21 20 M8 16L21 4");
        Icons["volume"] = G("M3 9H7L12 5V19L7 15H3Z M16 8A6 6 0 0 1 16 16 M19 5A10 10 0 0 1 19 19");
        Icons["volume-muted"] = G("M3 9H7L12 5V19L7 15H3Z M17 9L22 15 M22 9L17 15");
        Icons["expand"] = G("M3 9V3H9 M15 3H21V9 M21 15V21H15 M9 21H3V15");
        Icons["chevron-down"] = G("M6 9L12 15L18 9");
        Icons["chevron-right"] = G("M9 6L15 12L9 18");
        Icons["more"] = G("M12 5A1 1 0 1 1 12 3A1 1 0 1 1 12 5 M12 13A1 1 0 1 1 12 11A1 1 0 1 1 12 13 M12 21A1 1 0 1 1 12 19A1 1 0 1 1 12 21");
        Icons["layers"] = G("M2 8L12 3L22 8L12 13Z M2 12L12 17L22 12 M2 16L12 21L22 16");
        Icons["folder"] = G("M3 7V18Q3 20 5 20H19Q21 20 21 18V9Q21 7 19 7H11L9 4H5Q3 4 3 7Z");
        Icons["folder-open"] = G("M3 10V7Q3 5 5 5H9L11 7H19Q21 7 21 9 M3 10H22L19 20H2Z");
        Icons["video"] = G("M3 6H15V18H3Z M15 10L21 7V17L15 14");
        Icons["audio"] = G("M9 18V5L20 3V16 M9 5V9L20 7 M9 18A3 2 0 1 1 3 18A3 2 0 1 1 9 18 M20 16A3 2 0 1 1 14 16A3 2 0 1 1 20 16");
        Icons["file"] = G("M5 3H14L20 9V21H5Z M14 3V9H20 M8 14H16 M8 17H14");
        Icons["cpu"] = G("M6 6H18V18H6Z M9 9H15V15H9Z M8 2V6 M12 2V6 M16 2V6 M8 18V22 M12 18V22 M16 18V22 M2 8H6 M2 12H6 M2 16H6 M18 8H22 M18 12H22 M18 16H22");
        Icons["gpu"] = G("M3 5H21V17H3Z M3 17V21 M7 17V20H17V17 M12 11A4 4 0 1 1 4 11A4 4 0 1 1 12 11 M16 9H18 M16 12H18");
        Icons["info"] = G("M21 12A9 9 0 1 1 3 12A9 9 0 1 1 21 12 M12 11V17 M12 7V7.1");
        Icons["warning"] = G("M12 3L22 21H2Z M12 9V14 M12 17V17.1");
        Icons["check"] = G("M4 12L9 17L21 5");
        Icons["close"] = G("M5 5L19 19 M19 5L5 19");
        Icons["refresh"] = G("M20 8V3L16 7 M20 8A8 8 0 1 0 20 16");
        Icons["subtitles"] = G("M3 5H21V19H3Z M6 11H10 M14 11H18 M6 15H12 M15 15H18");
        Icons["theme"] = G("M12 3A9 9 0 1 0 21 12A7 7 0 0 1 12 3Z");
        Icons["tray"] = G("M3 15V21H21V15 M7 10L12 15L17 10 M12 3V15");
        Icons["time"] = G("M21 12A9 9 0 1 1 3 12A9 9 0 1 1 21 12 M12 6V12L16 14");
        Icons["remove"] = G("M3 6H21 M9 6V3H15V6 M5 6L6 21H18L19 6 M10 10V17 M14 10V17");
        Icons["mute"] = Icons["volume-muted"]; Icons["palette"] = Icons["theme"]; Icons["reset"] = Icons["refresh"]; Icons["external"] = Icons["expand"];
    }
    public AppIcon() { Width = 20; Height = 20; IsHitTestVisible = false; }
    public override void Render(DrawingContext context)
    {
        if (!Icons.TryGetValue(Kind, out var geometry)) return;
        var scale = Math.Min(Bounds.Width, Bounds.Height) / 24;
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation((Bounds.Width - scale * 24) / 2, (Bounds.Height - scale * 24) / 2)))
            context.DrawGeometry(null, new Pen(Foreground, 1.75, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geometry);
    }
}

