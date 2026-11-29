using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ZTMZ.PacenoteTool.WebDashboard;

/// <summary>
/// Gradient information for drawing commands
/// </summary>
public class GradientInfo
{
    [JsonPropertyName("type")]
    public string Type { get; set; } // "linear" or "radial"
    
    [JsonPropertyName("colors")]
    public List<uint> Colors { get; set; } = new List<uint>();
    
    [JsonPropertyName("x0")]
    public float X0 { get; set; }
    
    [JsonPropertyName("y0")]
    public float Y0 { get; set; }
    
    [JsonPropertyName("x1")]
    public float X1 { get; set; }
    
    [JsonPropertyName("y1")]
    public float Y1 { get; set; }
    
    [JsonPropertyName("r0")]
    public float R0 { get; set; }
    
    [JsonPropertyName("r1")]
    public float R1 { get; set; }
}

/// <summary>
/// Base class for all drawing commands</summary>
[JsonDerivedType(typeof(DrawGlassPanelCommand))]
[JsonDerivedType(typeof(ClearCommand))]
[JsonDerivedType(typeof(DrawLineCommand))]
[JsonDerivedType(typeof(DrawRectangleCommand))]
[JsonDerivedType(typeof(DrawRoundedRectangleCommand))]
[JsonDerivedType(typeof(FillRectangleCommand))]
[JsonDerivedType(typeof(FillRoundedRectangleCommand))]
[JsonDerivedType(typeof(DrawCircleCommand))]
[JsonDerivedType(typeof(FillCircleCommand))]
[JsonDerivedType(typeof(FillEllipseCommand))]
[JsonDerivedType(typeof(DrawTextCommand))]
[JsonDerivedType(typeof(DrawTextWithBackgroundCommand))]
[JsonDerivedType(typeof(DrawImageCommand))]
[JsonDerivedType(typeof(DrawImageRegionCommand))]
[JsonDerivedType(typeof(RotateCommand))]
[JsonDerivedType(typeof(RotateAtCommand))]
[JsonDerivedType(typeof(TranslateCommand))]
[JsonDerivedType(typeof(ScaleCommand))]
[JsonDerivedType(typeof(ResetTransformCommand))]
[JsonDerivedType(typeof(SaveCommand))]
[JsonDerivedType(typeof(RestoreCommand))]
[JsonDerivedType(typeof(SetClipCommand))]
[JsonDerivedType(typeof(ReleaseClipCommand))]
[JsonDerivedType(typeof(FillGeometryCommand))]
[JsonDerivedType(typeof(DrawGeometryCommand))]
public abstract class DrawingCommand
{
    [JsonPropertyName("type")]
    public abstract string Type { get; }
}

/// <summary>
/// A rounded glass surface. Radius, refraction and blur use dashboard-coordinate pixels.
/// Renderers without access to the scene behind the HUD draw a tinted panel and rim.
/// </summary>
public sealed class DrawGlassPanelCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "drawGlassPanel";
    [JsonPropertyName("x")] public float X { get; private set; }
    [JsonPropertyName("y")] public float Y { get; private set; }
    [JsonPropertyName("width")] public float Width { get; private set; }
    [JsonPropertyName("height")] public float Height { get; private set; }
    [JsonPropertyName("radius")] public float Radius { get; private set; }
    [JsonPropertyName("refraction")] public float Refraction { get; private set; }
    [JsonPropertyName("blur")] public float Blur { get; private set; }
    [JsonPropertyName("color")] public uint Color { get; private set; }
    [JsonPropertyName("slant"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float Slant { get; private set; }
    [JsonPropertyName("points"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float[]? Points { get; private set; }

    // Glass is bounded to a small convex polygon; capture uses its bounding box.
    public static DrawGlassPanelCommand? CreateGeometry(uint color, float[] points, float refraction = 8, float blur = 4, float cornerRadius = 0)
    {
        if (points.Length < 6 || points.Length > 16 || points.Length % 2 != 0) return null;
        var p = (float[])points.Clone();
        if (p.Any(v => !float.IsFinite(v) || Math.Abs(v) > 32768)) return null;
        var count = p.Length / 2;
        float left = p[0], right = p[0], top = p[1], bottom = p[1];
        double area = 0;
        for (var i = 0; i < count; i++)
        {
            var j = (i + 1) % count;
            area += (double)p[2*i] * p[2*j+1] - (double)p[2*j] * p[2*i+1];
            left = Math.Min(left, p[2*i]); right = Math.Max(right, p[2*i]);
            top = Math.Min(top, p[2*i+1]); bottom = Math.Max(bottom, p[2*i+1]);
        }
        if (Math.Abs(area) < .001 || right-left > 32768 || bottom-top > 32768) return null;
        if (area < 0)
            for (int i = 0, j = count-1; i < j; i++, j--)
            {
                (p[2*i], p[2*j]) = (p[2*j], p[2*i]);
                (p[2*i+1], p[2*j+1]) = (p[2*j+1], p[2*i+1]);
            }
        for (var i = 0; i < count; i++)
        {
            var j = (i+1) % count;
            double dx = p[2*j]-p[2*i], dy = p[2*j+1]-p[2*i+1];
            if (dx*dx+dy*dy < .000001) return null;
            for (var k = 0; k < count; k++)
                if (dx*(p[2*k+1]-p[2*i+1])-dy*(p[2*k]-p[2*i]) < -.001) return null;
        }
        // Keep tangent points away from their neighbouring corner's arc.
        cornerRadius = float.IsFinite(cornerRadius) ? Math.Clamp(cornerRadius, 0, 64) : 0;
        for (var i = 0; i < count; i++)
        {
            var prev=(i+count-1)%count; var next=(i+1)%count;
            double ax=p[2*i]-p[2*prev], ay=p[2*i+1]-p[2*prev+1];
            double bx=p[2*next]-p[2*i], by=p[2*next+1]-p[2*i+1];
            var al=Math.Sqrt(ax*ax+ay*ay); var bl=Math.Sqrt(bx*bx+by*by);
            var cosine=Math.Clamp((ax*bx+ay*by)/(al*bl),-1,1);
            var tangent=Math.Sqrt(Math.Max(0,(1-cosine)/Math.Max(.000001,1+cosine)));
            if(tangent>0)cornerRadius=Math.Min(cornerRadius,(float)(.45*Math.Min(al,bl)/tangent));
        }
        var command = Create(color, left, top, right, bottom, cornerRadius, refraction, blur);
        if (command != null) command.Points = p;
        return command;
    }

    public static DrawGlassPanelCommand? Create(uint color, float left, float top,
        float right, float bottom, float radius, float refraction = 8, float blur = 4, float slant = 0)
    {
        if (!float.IsFinite(left) || !float.IsFinite(top) || !float.IsFinite(right)
            || !float.IsFinite(bottom)) return null;
        left = Math.Clamp(left, -32768, 32768);
        top = Math.Clamp(top, -32768, 32768);
        right = Math.Clamp(right, -32768, 32768);
        bottom = Math.Clamp(bottom, -32768, 32768);
        var width = Math.Min(32768, right - left);
        var height = Math.Min(32768, bottom - top);
        if (width <= 0 || height <= 0) return null;
        slant = Math.Clamp(float.IsFinite(slant) ? slant : 0, 0, Math.Min(width * .4f, height * .8f));
        return new DrawGlassPanelCommand {
            X = left, Y = top, Width = width, Height = height, Color = color,
            Slant = slant,
            Radius = Math.Clamp(float.IsFinite(radius) ? radius : 0, 0, Math.Min(width - slant, height) / 2),
            Refraction = Math.Clamp(float.IsFinite(refraction) ? refraction : 8, 0, 64),
            Blur = Math.Clamp(float.IsFinite(blur) ? blur : 4, 0, 32)
        };
    }
}

/// <summary>
/// Clear the canvas
/// </summary>
public class ClearCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "clear";
    
    [JsonPropertyName("color")]
    public uint? Color { get; set; }
}

/// <summary>
/// Draw a line
/// </summary>
public class DrawLineCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "drawLine";
    
    [JsonPropertyName("x1")]
    public float X1 { get; set; }
    
    [JsonPropertyName("y1")]
    public float Y1 { get; set; }
    
    [JsonPropertyName("x2")]
    public float X2 { get; set; }
    
    [JsonPropertyName("y2")]
    public float Y2 { get; set; }
    
    [JsonPropertyName("thickness")]
    public float Thickness { get; set; }
    
    [JsonPropertyName("color")]
    public uint Color { get; set; }

}

/// <summary>
/// Draw a rectangle outline
/// </summary>
public class DrawRectangleCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "drawRectangle";
    
    [JsonPropertyName("x")]
    public float X { get; set; }
    
    [JsonPropertyName("y")]
    public float Y { get; set; }
    
    [JsonPropertyName("width")]
    public float Width { get; set; }
    
    [JsonPropertyName("height")]
    public float Height { get; set; }
    
    [JsonPropertyName("thickness")]
    public float Thickness { get; set; }
    
    [JsonPropertyName("color")]
    public uint Color { get; set; }
}

/// <summary>
/// Draw a rounded rectangle outline.
/// </summary>
public class DrawRoundedRectangleCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "drawRoundedRectangle";

    [JsonPropertyName("x")]
    public float X { get; set; }

    [JsonPropertyName("y")]
    public float Y { get; set; }

    [JsonPropertyName("width")]
    public float Width { get; set; }

    [JsonPropertyName("height")]
    public float Height { get; set; }

    [JsonPropertyName("radius")]
    public float Radius { get; set; }

    [JsonPropertyName("thickness")]
    public float Thickness { get; set; }

    [JsonPropertyName("color")]
    public uint Color { get; set; }
}

/// <summary>
/// Fill a rectangle
/// </summary>
public class FillRectangleCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "fillRectangle";
    
    [JsonPropertyName("x")]
    public float X { get; set; }
    
    [JsonPropertyName("y")]
    public float Y { get; set; }
    
    [JsonPropertyName("width")]
    public float Width { get; set; }
    
    [JsonPropertyName("height")]
    public float Height { get; set; }
    
    [JsonPropertyName("color")]
    public uint Color { get; set; }
    
    [JsonPropertyName("gradient")]
    public GradientInfo Gradient { get; set; }
}

/// <summary>
/// Fill a rounded rectangle
/// </summary>
public class FillRoundedRectangleCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "fillRoundedRectangle";

    [JsonPropertyName("x")]
    public float X { get; set; }

    [JsonPropertyName("y")]
    public float Y { get; set; }

    [JsonPropertyName("width")]
    public float Width { get; set; }

    [JsonPropertyName("height")]
    public float Height { get; set; }

    [JsonPropertyName("radius")]
    public float Radius { get; set; }

    [JsonPropertyName("color")]
    public uint Color { get; set; }

    [JsonPropertyName("gradient")]
    public GradientInfo Gradient { get; set; }
}

/// <summary>
/// Draw a circle outline
/// </summary>
public class DrawCircleCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "drawCircle";
    
    [JsonPropertyName("x")]
    public float X { get; set; }
    
    [JsonPropertyName("y")]
    public float Y { get; set; }
    
    [JsonPropertyName("radius")]
    public float Radius { get; set; }
    
    [JsonPropertyName("thickness")]
    public float Thickness { get; set; }
    
    [JsonPropertyName("color")]
    public uint Color { get; set; }
}

/// <summary>
/// Fill a circle
/// </summary>
public class FillCircleCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "fillCircle";
    
    [JsonPropertyName("x")]
    public float X { get; set; }
    
    [JsonPropertyName("y")]
    public float Y { get; set; }
    
    [JsonPropertyName("radius")]
    public float Radius { get; set; }
    
    [JsonPropertyName("color")]
    public uint Color { get; set; }

    [JsonPropertyName("gradient")]
    public GradientInfo Gradient { get; set; }
}

/// <summary>
/// Fill an ellipse
/// </summary>
public class FillEllipseCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "fillEllipse";

    [JsonPropertyName("x")]
    public float X { get; set; }

    [JsonPropertyName("y")]
    public float Y { get; set; }

    [JsonPropertyName("radiusX")]
    public float RadiusX { get; set; }

    [JsonPropertyName("radiusY")]
    public float RadiusY { get; set; }

    [JsonPropertyName("color")]
    public uint Color { get; set; }

    [JsonPropertyName("gradient")]
    public GradientInfo Gradient { get; set; }
}

/// <summary>
/// Draw text
/// </summary>
public class DrawTextCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "drawText";
    
    [JsonPropertyName("x")]
    public float X { get; set; }
    
    [JsonPropertyName("y")]
    public float Y { get; set; }
    
    [JsonPropertyName("text")]
    public string Text { get; set; } = "";
    
    [JsonPropertyName("fontName")]
    public string FontName { get; set; } = "Arial";
    
    [JsonPropertyName("fontSize")]
    public float FontSize { get; set; } = 14;

    [JsonPropertyName("fontWeight")]
    public int FontWeight { get; set; } = 400;

    [JsonPropertyName("fontStyle")]
    public string FontStyle { get; set; } = "normal";

    [JsonPropertyName("textWidth")]
    public float TextWidth { get; set; }

    [JsonPropertyName("textHeight")]
    public float TextHeight { get; set; }

    [JsonPropertyName("baseline")]
    public float Baseline { get; set; }

    [JsonPropertyName("lineHeight")]
    public float LineHeight { get; set; }
    
    [JsonPropertyName("color")]
    public uint Color { get; set; }
}

/// <summary>
/// Draw text with background
/// </summary>
public class DrawTextWithBackgroundCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "drawTextWithBackground";
    
    [JsonPropertyName("x")]
    public float X { get; set; }
    
    [JsonPropertyName("y")]
    public float Y { get; set; }
    
    [JsonPropertyName("text")]
    public string Text { get; set; } = "";
    
    [JsonPropertyName("fontName")]
    public string FontName { get; set; } = "Arial";
    
    [JsonPropertyName("fontSize")]
    public float FontSize { get; set; } = 14;

    [JsonPropertyName("fontWeight")]
    public int FontWeight { get; set; } = 400;

    [JsonPropertyName("fontStyle")]
    public string FontStyle { get; set; } = "normal";

    [JsonPropertyName("textWidth")]
    public float TextWidth { get; set; }

    [JsonPropertyName("textHeight")]
    public float TextHeight { get; set; }

    [JsonPropertyName("baseline")]
    public float Baseline { get; set; }

    [JsonPropertyName("lineHeight")]
    public float LineHeight { get; set; }
    
    [JsonPropertyName("color")]
    public uint Color { get; set; }
    
    [JsonPropertyName("bgColor")]
    public uint BgColor { get; set; }
}

/// <summary>
/// Draw an image
/// </summary>
public class DrawImageCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "drawImage";
    
    [JsonPropertyName("imageKey")]
    public string ImageKey { get; set; } = "";

    // Lets a client recover an image that was not preloaded, such as after a
    // dashboard is enabled while the web page is already connected.
    [JsonPropertyName("imageUrl"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string ImageUrl { get; set; }
    
    [JsonPropertyName("x")]
    public float X { get; set; }
    
    [JsonPropertyName("y")]
    public float Y { get; set; }
    
    [JsonPropertyName("width")]
    public float? Width { get; set; }
    
    [JsonPropertyName("height")]
    public float? Height { get; set; }

    [JsonPropertyName("opacity"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? Opacity { get; set; }
}

/// <summary>
/// Draw a region of an image
/// </summary>
public class DrawImageRegionCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "drawImageRegion";
    
    [JsonPropertyName("imageKey")]
    public string ImageKey { get; set; } = "";

    [JsonPropertyName("imageUrl"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string ImageUrl { get; set; }
    
    [JsonPropertyName("srcX")]
    public float SrcX { get; set; }
    
    [JsonPropertyName("srcY")]
    public float SrcY { get; set; }
    
    [JsonPropertyName("srcWidth")]
    public float SrcWidth { get; set; }
    
    [JsonPropertyName("srcHeight")]
    public float SrcHeight { get; set; }
    
    [JsonPropertyName("destX")]
    public float DestX { get; set; }
    
    [JsonPropertyName("destY")]
    public float DestY { get; set; }
    
    [JsonPropertyName("destWidth")]
    public float DestWidth { get; set; }
    
    [JsonPropertyName("destHeight")]
    public float DestHeight { get; set; }
}

/// <summary>
/// Rotate transform
/// </summary>
public class RotateCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "rotate";
    
    [JsonPropertyName("angle")]
    public float Angle { get; set; }
}

/// <summary>
/// Rotate at a specific point
/// </summary>
public class RotateAtCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "rotateAt";
    
    [JsonPropertyName("angle")]
    public float Angle { get; set; }
    
    [JsonPropertyName("centerX")]
    public float CenterX { get; set; }
    
    [JsonPropertyName("centerY")]
    public float CenterY { get; set; }
}

/// <summary>
/// Translate transform
/// </summary>
public class TranslateCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "translate";
    
    [JsonPropertyName("x")]
    public float X { get; set; }
    
    [JsonPropertyName("y")]
    public float Y { get; set; }
}

/// <summary>
/// Scale transform
/// </summary>
public class ScaleCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "scale";
    
    [JsonPropertyName("x")]
    public float X { get; set; }
    
    [JsonPropertyName("y")]
    public float Y { get; set; }
}

/// <summary>
/// Reset transform
/// </summary>
public class ResetTransformCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "resetTransform";
}

/// <summary>
/// Save graphics state
/// </summary>
public class SaveCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "save";
}

/// <summary>
/// Restore graphics state
/// </summary>
public class RestoreCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "restore";
}

/// <summary>
/// Set clipping region
/// </summary>
public class SetClipCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "setClip";
    
    [JsonPropertyName("x")]
    public float X { get; set; }
    
    [JsonPropertyName("y")]
    public float Y { get; set; }
    
    [JsonPropertyName("width")]
    public float Width { get; set; }
    
    [JsonPropertyName("height")]
    public float Height { get; set; }
}

/// <summary>
/// Release clipping region
/// </summary>
public class ReleaseClipCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "releaseClip";
}

/// <summary>
/// Fill a geometry path (polygon)
/// </summary>
public class FillGeometryCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "fillGeometry";
    
    [JsonPropertyName("points")]
    public float[] Points { get; set; } = new float[0]; // [x1, y1, x2, y2, ...]
    
    [JsonPropertyName("color")]
    public uint Color { get; set; }

    [JsonPropertyName("gradient")]
    public GradientInfo Gradient { get; set; }
}

/// <summary>
/// Draw a geometry path outline (polygon)
/// </summary>
public class DrawGeometryCommand : DrawingCommand
{
    [JsonPropertyName("type")]
    public override string Type => "drawGeometry";
    
    [JsonPropertyName("points")]
    public float[] Points { get; set; } = new float[0]; // [x1, y1, x2, y2, ...]
    
    [JsonPropertyName("color")]
    public uint Color { get; set; }
    
    [JsonPropertyName("thickness")]
    public float Thickness { get; set; }
}
