#nullable enable
using System;
using System.Globalization;
#if AVALONIA_UI
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
namespace ZTMZ.PacenoteTool.Avalonia.Views;
#else
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
namespace ZTMZ.PacenoteTool.WpfGUI.Views;
#endif

public partial class VoiceCoverageBadge : UserControl
{
    public VoiceCoverageBadge() => InitializeComponent();
}

public sealed class VoiceCoverageColorConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not float percentage)
            return null;

        // Blend muted rose, amber and sage over the current card background.
        var fraction = Math.Clamp(percentage, 0f, 1f);
        var low = Color.FromArgb(44, 193, 98, 106);
        var middle = Color.FromArgb(44, 202, 145, 55);
        var high = Color.FromArgb(44, 49, 149, 115);
        var color = fraction < .5f
            ? Blend(low, middle, fraction * 2)
            : Blend(middle, high, fraction * 2 - 1);

        return new SolidColorBrush(color);
    }

    private static Color Blend(Color from, Color to, float t) => Color.FromArgb(
        from.A,
        (byte)(from.R + (to.R - from.R) * t),
        (byte)(from.G + (to.G - from.G) * t),
        (byte)(from.B + (to.B - from.B) * t));

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
