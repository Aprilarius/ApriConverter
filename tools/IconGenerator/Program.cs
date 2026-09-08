using System.Drawing;
using System.Drawing.Drawing2D;

var sizes = new[] { 16, 32, 48, 64, 128, 256 };
var pngsBySize = new Dictionary<int, byte[]>();

foreach (var size in sizes)
    pngsBySize[size] = RenderGlyphPng(size);

var outputPath = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ApriConverter.App", "Assets", "app.ico");
outputPath = Path.GetFullPath(outputPath);
Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
WriteIco(outputPath, pngsBySize);
Console.WriteLine($"Wrote {outputPath}");

static byte[] RenderGlyphPng(int size)
{
    using var bitmap = new Bitmap(size, size);
    using var g = Graphics.FromImage(bitmap);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.Clear(Color.Transparent);

    var scale = size / 100f;
    var green = ColorTranslator.FromHtml("#5CF29A");
    using var pen = new Pen(green, 10f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
    using var brush = new SolidBrush(green);

    // Left angle bracket "<"
    g.DrawLines(pen, new[]
    {
        new PointF(38 * scale, 20 * scale),
        new PointF(15 * scale, 50 * scale),
        new PointF(38 * scale, 80 * scale)
    });

    // Right angle bracket ">"
    g.DrawLines(pen, new[]
    {
        new PointF(62 * scale, 20 * scale),
        new PointF(85 * scale, 50 * scale),
        new PointF(62 * scale, 80 * scale)
    });

    // Nested play triangle
    g.FillPolygon(brush, new[]
    {
        new PointF(44 * scale, 38 * scale),
        new PointF(44 * scale, 62 * scale),
        new PointF(66 * scale, 50 * scale)
    });

    using var stream = new MemoryStream();
    bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
    return stream.ToArray();
}

static void WriteIco(string path, Dictionary<int, byte[]> pngsBySize)
{
    using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
    using var writer = new BinaryWriter(fs);

    var entries = pngsBySize.OrderBy(kv => kv.Key).ToList();
    const int headerSize = 6;
    const int entrySize = 16;
    var dataOffset = headerSize + entrySize * entries.Count;

    // ICONDIR
    writer.Write((ushort)0);      // reserved
    writer.Write((ushort)1);      // type: 1 = icon
    writer.Write((ushort)entries.Count);

    // ICONDIRENTRY[]
    var runningOffset = dataOffset;
    foreach (var (size, png) in entries)
    {
        writer.Write((byte)(size >= 256 ? 0 : size));  // width, 0 means 256
        writer.Write((byte)(size >= 256 ? 0 : size));  // height, 0 means 256
        writer.Write((byte)0);                          // color count (0 = no palette)
        writer.Write((byte)0);                          // reserved
        writer.Write((ushort)1);                         // color planes
        writer.Write((ushort)32);                        // bits per pixel
        writer.Write((uint)png.Length);
        writer.Write((uint)runningOffset);
        runningOffset += png.Length;
    }

    // Image data
    foreach (var (_, png) in entries)
        writer.Write(png);
}
