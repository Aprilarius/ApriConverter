using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Apriconverter.Desktop;

/// <summary>Immutable pixel ownership shared by the UI and retained render operations.</summary>
public sealed class GlassFrame : IDisposable
{
    private int references = 1;
    internal SKImage Image { get; }
    public static int ActiveFrames => Volatile.Read(ref activeFrames);
    private static int activeFrames;
    private GlassFrame(SKImage image) { Image = image; Interlocked.Increment(ref activeFrames); }
    public static GlassFrame Capture(Bitmap source)
    {
        using var pixels = new SKBitmap(new SKImageInfo(source.PixelSize.Width, source.PixelSize.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var buffer = new PixelBuffer(pixels);
        source.CopyPixels(buffer);
        pixels.SetImmutable();
        return new GlassFrame(SKImage.FromBitmap(pixels));
    }
    internal GlassFrame Retain() { Interlocked.Increment(ref references); return this; }
    public void Dispose() { if (Interlocked.Decrement(ref references) == 0) { Image.Dispose(); Interlocked.Decrement(ref activeFrames); } }
    private sealed class PixelBuffer(SKBitmap bitmap) : ILockedFramebuffer
    {
        public IntPtr Address => bitmap.GetPixels();
        public PixelSize Size => new(bitmap.Width, bitmap.Height);
        public int RowBytes => bitmap.RowBytes;
        public Vector Dpi => new(96, 96);
        public PixelFormat Format => PixelFormat.Bgra8888;
        public AlphaFormat AlphaFormat => AlphaFormat.Premul;
        public void Dispose() { }
    }
}

/// <summary>Local media-backed refraction; the desktop and text are never captured.</summary>
public sealed class LiquidGlassSurface : Control
{
    public static readonly StyledProperty<bool> GlassEnabledProperty = AvaloniaProperty.Register<LiquidGlassSurface, bool>(nameof(GlassEnabled), true);
    public static readonly StyledProperty<double> IntensityProperty = AvaloniaProperty.Register<LiquidGlassSurface, double>(nameof(Intensity), 65);
    public static readonly StyledProperty<Color> TintProperty = AvaloniaProperty.Register<LiquidGlassSurface, Color>(nameof(Tint), Color.Parse("#19222F"));
    public static readonly StyledProperty<double> RadiusProperty = AvaloniaProperty.Register<LiquidGlassSurface, double>(nameof(Radius), 24);
    public bool GlassEnabled { get => GetValue(GlassEnabledProperty); set => SetValue(GlassEnabledProperty, value); }
    public double Intensity { get => GetValue(IntensityProperty); set => SetValue(IntensityProperty, value); }
    public Color Tint { get => GetValue(TintProperty); set => SetValue(TintProperty, value); }
    public double Radius { get => GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }
    public Control? MediaViewport { get; set; }
    private GlassFrame? frame;
    private Point pointer = new(.25, 0);
    public static string? ShaderError { get; private set; }
    public static long RenderedSurfaces => Interlocked.Read(ref renderedSurfaces);
    private static long renderedSurfaces;
    private static readonly Lazy<SKRuntimeEffect?> GlassEffect = new(() => {
        var result = SKRuntimeEffect.CreateShader(ShaderSource, out var error);
        ShaderError = error; return result;
    });
    static LiquidGlassSurface() => AffectsRender<LiquidGlassSurface>(GlassEnabledProperty, IntensityProperty, TintProperty, RadiusProperty);
    public LiquidGlassSurface() { IsHitTestVisible = false; DetachedFromVisualTree += (_, _) => SetFrame(null); }
    public void SetFrame(GlassFrame? value)
    {
        var previous = frame; frame = value?.Retain(); previous?.Dispose(); InvalidateVisual();
    }
    public void SetPointer(Point position)
    {
        if (!GlassEnabled || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        pointer = new(Math.Clamp(position.X / Bounds.Width, 0, 1), Math.Clamp(position.Y / Bounds.Height, 0, 1));
        InvalidateVisual();
    }
    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var radius = Math.Min(Radius, Math.Min(bounds.Width, bounds.Height) / 2);
        context.DrawRectangle(new SolidColorBrush(Tint), null, bounds, radius, radius);
        if (!GlassEnabled) return;
        var origin = new Point(); var scale = 1d;
        if (frame != null && MediaViewport is { } viewport && viewport.Bounds.Width > 0 && viewport.Bounds.Height > 0) {
            var imageScale = Math.Min(viewport.Bounds.Width / frame.Image.Width, viewport.Bounds.Height / frame.Image.Height);
            var topLeft = this.TranslatePoint(default, viewport) ?? default;
            origin = new((topLeft.X - (viewport.Bounds.Width - frame.Image.Width * imageScale) / 2) / imageScale,
                (topLeft.Y - (viewport.Bounds.Height - frame.Image.Height * imageScale) / 2) / imageScale);
            scale = 1 / imageScale;
        }
        context.Custom(new GlassOperation(bounds, radius, Intensity, Tint, pointer, origin, scale, frame?.Retain()));
    }
    private sealed class GlassOperation(Rect bounds, double radius, double intensity, Color tint, Point pointer, Point origin, double scale, GlassFrame? frame) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point point) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() => frame?.Dispose();
        public void Render(ImmediateDrawingContext context)
        {
            var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (feature == null || GlassEffect.Value is not { } effect) return;
            using var lease = feature.Lease();
            using var imageShader = frame?.Image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp) ?? SKShader.CreateColor(SKColors.Black);
            var uniforms = new SKRuntimeEffectUniforms(effect) {
                ["size"] = new[] { (float)bounds.Width, (float)bounds.Height }, ["radius"] = (float)radius,
                ["strength"] = (float)(double.IsFinite(intensity) ? Math.Clamp(intensity / 100, 0, 1) : .65),
                ["tint"] = new[] { tint.R / 255f, tint.G / 255f, tint.B / 255f },
                ["pointer"] = new[] { (float)pointer.X, (float)pointer.Y },
                ["origin"] = new[] { (float)origin.X, (float)origin.Y }, ["scale"] = (float)scale,
                ["imageSize"] = new[] { (float)(frame?.Image.Width ?? 1), (float)(frame?.Image.Height ?? 1) },
                ["hasImage"] = frame == null ? 0f : 1f
            };
            var children = new SKRuntimeEffectChildren(effect) { ["scene"] = imageShader };
            using var shader = effect.ToShader(uniforms, children);
            using var paint = new SKPaint { Shader = shader, IsAntialias = true };
            lease.SkCanvas.DrawRect(new SKRect(0, 0, (float)bounds.Width, (float)bounds.Height), paint);
            Interlocked.Increment(ref renderedSurfaces);
        }
    }
    private const string ShaderSource = """
        uniform shader scene;
        uniform float2 size;
        uniform float radius;
        uniform float strength;
        uniform float3 tint;
        uniform float2 pointer;
        uniform float2 origin;
        uniform float scale;
        uniform float2 imageSize;
        uniform float hasImage;
        float distanceToEdge(float2 p) {
            float2 q = abs(p - size * 0.5) - size * 0.5 + radius;
            return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
        }
        half3 sampleScene(float2 p) {
            if (hasImage < 0.5) return half3(tint * (0.8 + 0.25 * p.y / max(size.y, 1.0)));
            float2 uv = origin + p * scale;
            if (uv.x < 0.0 || uv.y < 0.0 || uv.x > imageSize.x || uv.y > imageSize.y) return half3(0.0);
            return scene.eval(uv).rgb;
        }
        half4 main(float2 p) {
            float d = distanceToEdge(p);
            float alpha = 1.0 - smoothstep(-0.7, 0.7, d);
            if (alpha < 0.001) return half4(0.0);
            float2 normal = normalize(float2(distanceToEdge(p + float2(1.0, 0.0)) - distanceToEdge(p - float2(1.0, 0.0)),
                distanceToEdge(p + float2(0.0, 1.0)) - distanceToEdge(p - float2(0.0, 1.0))) + float2(0.00001));
            float edge = exp(-abs(d) * 0.13);
            float2 refracted = p - normal * edge * (4.0 + strength * 10.0);
            float blur = 2.0 + strength * 4.0;
            half3 colour = sampleScene(refracted) * 0.2;
            colour += sampleScene(refracted + float2(blur, 0.0)) * 0.1;
            colour += sampleScene(refracted - float2(blur, 0.0)) * 0.1;
            colour += sampleScene(refracted + float2(0.0, blur)) * 0.1;
            colour += sampleScene(refracted - float2(0.0, blur)) * 0.1;
            colour += sampleScene(refracted + float2(blur, blur)) * 0.1;
            colour += sampleScene(refracted - float2(blur, blur)) * 0.1;
            colour += sampleScene(refracted + float2(blur, -blur)) * 0.1;
            colour += sampleScene(refracted + float2(-blur, blur)) * 0.1;
            // A tinted body keeps controls readable over bright frames.
            colour = mix(colour, half3(tint), hasImage * (0.80 - strength * 0.10));
            float2 light = normalize(pointer * size - size * 0.5 + float2(-size.x * 0.35, -size.y));
            float rim = exp(-abs(d + 1.1) * 1.25);
            float reflection = rim * (0.10 + 0.42 * max(dot(normal, light), 0.0));
            colour += half3(reflection + (1.0 - p.y / size.y) * 0.025);
            return half4(colour * alpha, alpha);
        }
        """;
}
