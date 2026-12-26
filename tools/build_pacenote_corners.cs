#:property TargetFramework=net10.0-windows
#:property UseWindowsForms=true
#:property PublishAot=false

// dotnet run --file tools/build_pacenote_corners.cs -- <artwork directory>
// Render the numbered and ungraded arrow family for build_pacenote_icon_pack.py.
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

if (args.Length != 1) throw new ArgumentException("Specify the output directory for the corner PNGs.");
Directory.CreateDirectory(args[0]);

// These are *icon* deflections from straight ahead, not stage classification
// thresholds. Keep the arc progressively flatter and the arrowhead tangent to it.
var turns = new (string Grade, double Deflection, float Radius, float Lead, string Colour)[]
{
    ("1",      105,  30, 32, "#FF001B"),
    ("2",       86,  35, 28, "#FF7818"),
    ("3",       68,  42, 20, "#FFAA09"),
    ("4",       52,  50, 16, "#F6EF05"),
    ("5",       39,  64, 12, "#C4DE28"),
    ("6",       27,  91,  9, "#7BC631"),
    ("7",       16, 150,  7, "#25EF12"),
    ("flat",    10, 230,  8, "#25EF12"),
    ("",        72,  42, 20, "#72B53E"),
    ("slight",  23, 106,  9, "#72B53E")
};

foreach (var (grade, angle, radius, lead, colour) in turns)
foreach (var right in new[] { false, true })
{
    const int scale = 4;
    using var image = new Bitmap(128 * scale, 128 * scale);
    using var g = Graphics.FromImage(image);
    g.ScaleTransform(scale, scale);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    var ink = ColorTranslator.FromHtml(colour);
    using var swatch = new Pen(ink, 20) { StartCap = LineCap.Round, EndCap = LineCap.Round };
    g.DrawLine(swatch, 24, 39, 102, 29);
    g.DrawLine(swatch, 19, 56, 108, 45);
    g.DrawLine(swatch, 18, 72, 109, 61);
    g.DrawLine(swatch, 20, 88, 108, 77);
    g.DrawLine(swatch, 21, 102, 105, 93);

    bool ungraded = grade is "" or "slight";
    // Mirror just the turn. Leave space at bottom left for a readable grade.
    float startX = ungraded ? 64 + (right ? -1 : 1) * (grade == "" ? 26 : 10) : right ? 57 : 87;
    var saved = g.Save();
    g.TranslateTransform(startX, 98);
    if (right) g.ScaleTransform(-1, 1);
    using var shaft = new GraphicsPath();
    shaft.AddLine(0, 0, 0, -lead);
    shaft.AddArc(-2 * radius, -lead - radius, 2 * radius, 2 * radius, 0, -(float)angle);
    var end = shaft.GetLastPoint();
    double radians = angle * Math.PI / 180;
    float dx = -(float)Math.Sin(radians), dy = -(float)Math.Cos(radians);
    PointF Offset(float forward, float sideways) =>
        new(end.X + dx * forward - dy * sideways, end.Y + dy * forward + dx * sideways);
    using var head = new GraphicsPath();
    head.AddPolygon(new PointF[] { Offset(26, 0), Offset(-2, -14), Offset(-2, 14) });
    using var outline = new Pen(Color.White, 7) { LineJoin = LineJoin.Round };
    using var halo = new Pen(Color.White, 15) { EndCap = LineCap.Round };
    using var stroke = new Pen(Color.Black, 8) { EndCap = LineCap.Round };
    if (ungraded) stroke.DashPattern = [1.35f, .5f];
    g.DrawPath(halo, shaft);
    g.DrawPath(outline, head);
    g.FillEllipse(Brushes.White, -11, -11, 22, 22);
    g.DrawPath(stroke, shaft);
    g.FillPath(Brushes.Black, head);
    g.FillEllipse(Brushes.Black, -7.5f, -7.5f, 15, 15);
    g.Restore(saved);

    if (grade == "flat")
    {
        // Same full-throttle mark as opens_to_flat.
        using var chevrons = new GraphicsPath();
        foreach (int y in new[] { 68, 86 })
        {
            chevrons.StartFigure();
            chevrons.AddLines(new Point[] { new(17, y), new(29, y - 12), new(41, y) });
        }
        halo.StartCap = stroke.StartCap = LineCap.Round;
        halo.LineJoin = stroke.LineJoin = LineJoin.Round;
        g.DrawPath(halo, chevrons);
        g.DrawPath(stroke, chevrons);
    }
    else if (!ungraded)
    {
        using var number = new GraphicsPath();
        using var family = new FontFamily("Arial");
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        number.AddString(grade, family, (int)FontStyle.Bold, 45, new PointF(30, 85), format);
        g.DrawPath(outline, number);
        g.FillPath(Brushes.Black, number);
    }

    using var png = new Bitmap(128, 128);
    using var output = Graphics.FromImage(png);
    output.InterpolationMode = InterpolationMode.HighQualityBicubic;
    output.PixelOffsetMode = PixelOffsetMode.HighQuality;
    output.DrawImage(image, 0, 0, 128, 128);
    string name = (grade.Length == 0 ? "" : grade + "_") + (right ? "right" : "left");
    png.Save(Path.Combine(args[0], name + ".png"), ImageFormat.Png);
}
