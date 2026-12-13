using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace GameLauncher;

internal static class LauncherTheme
{
    private static readonly Color ButtonText = Rgb(8, 21, 18);
    private static readonly Color NeutralCanvas = Rgb(13, 17, 20);
    private static readonly Color White = Rgb(255, 255, 255);

    internal static (Color? Accent, bool LightPlate) ReadIconColors(ReadOnlySpan<byte> pixels)
    {
        Span<(double Weight, double Red, double Green, double Blue)> hues = stackalloc (double, double, double, double)[12];
        hues.Clear();
        double opacity = 0;
        double brightness = 0;

        for (int i = 0; i < pixels.Length; i += 4)
        {
            int alpha = pixels[i + 3];
            if (alpha < 96)
            {
                continue;
            }

            double red = pixels[i + 2] / (double)alpha;
            double green = pixels[i + 1] / (double)alpha;
            double blue = pixels[i] / (double)alpha;
            opacity += alpha;
            brightness += 0.213 * pixels[i + 2] + 0.715 * pixels[i + 1] + 0.072 * pixels[i];
            double max = Math.Max(red, Math.Max(green, blue));
            double chroma = max - Math.Min(red, Math.Min(green, blue));
            if (chroma < 0.09 || max < 0.14)
            {
                continue;
            }

            double sector = max == red ? (green - blue) / chroma
                : max == green ? 2 + (blue - red) / chroma
                : 4 + (red - green) / chroma;
            int bin = ((int)Math.Floor(sector * 2) + hues.Length) % hues.Length;
            double weight = chroma * max * alpha / 255;
            ref var hue = ref hues[bin];
            hue.Weight += weight;
            hue.Red += weight * red;
            hue.Green += weight * green;
            hue.Blue += weight * blue;
        }

        int strongest = 0;
        for (int i = 1; i < hues.Length; i++)
        {
            if (hues[i].Weight > hues[strongest].Weight)
            {
                strongest = i;
            }
        }

        var center = hues[strongest];
        bool lightPlate = brightness < 0.28 * opacity;
        if (center.Weight == 0)
        {
            return (opacity > 0 ? Rgb(186, 196, 206) : null, lightPlate);
        }

        // Include neighboring hues so a gradient crossing a bin edge keeps its dominant color.
        var left = hues[(strongest + hues.Length - 1) % hues.Length];
        var right = hues[(strongest + 1) % hues.Length];
        double total = center.Weight + 0.5 * (left.Weight + right.Weight);
        return (Rgb(
            ToByte((center.Red + 0.5 * (left.Red + right.Red)) / total),
            ToByte((center.Green + 0.5 * (left.Green + right.Green)) / total),
            ToByte((center.Blue + 0.5 * (left.Blue + right.Blue)) / total)), lightPlate);
    }

    internal static void Apply(Color? accent)
    {
        var resources = (ResourceDictionary)Application.Current.Resources.ThemeDictionaries["Dark"];
        Color canvas = accent is { } iconColor ? Mix(NeutralCanvas, iconColor, 0.085) : Rgb(16, 23, 25);
        Color play = accent is { } gameColor ? ReadableAccent(gameColor) : Rgb(96, 228, 193);
        Color highlight = accent is null ? Rgb(124, 245, 219) : Mix(play, White, 0.18);
        Color pressed = accent is null ? Rgb(77, 206, 173) : Mix(play, canvas, 0.10);

        ((SolidColorBrush)resources["LauncherCanvasBrush"]).Color = canvas;
        ((SolidColorBrush)resources["LauncherAccentBrush"]).Color = highlight;
        ((SolidColorBrush)resources["LauncherPlayBrush"]).Color = play;
        ((SolidColorBrush)resources["LauncherPlayHoverBrush"]).Color = highlight;
        ((SolidColorBrush)resources["LauncherPlayPressedBrush"]).Color = pressed;

        var hero = ((LinearGradientBrush)resources["LauncherHeroBrush"]).GradientStops;
        hero[0].Color = canvas;
        hero[1].Color = accent is null ? Rgb(24, 48, 52) : Mix(canvas, play, 0.24);

        RecolorStops((LinearGradientBrush)resources["LauncherHeroScrimBrush"], canvas);
        RecolorStops((LinearGradientBrush)resources["LauncherHeroFadeBrush"], canvas);
    }

    internal static RadialGradientBrush CreateCardBackdrop(Color? accent)
    {
        Color background = Rgb(15, 22, 28);
        Color glow = accent is { } iconColor ? ReadableAccent(iconColor) : Rgb(124, 183, 192);
        return new RadialGradientBrush
        {
            Center = new Point(0.81, 0.46),
            GradientOrigin = new Point(0.81, 0.46),
            RadiusX = 0.65,
            RadiusY = 0.92,
            GradientStops =
            {
                new GradientStop { Color = Mix(background, glow, 0.46), Offset = 0 },
                new GradientStop { Color = Mix(background, glow, 0.25), Offset = 0.47 },
                new GradientStop { Color = background, Offset = 1 }
            }
        };
    }

    private static void RecolorStops(LinearGradientBrush brush, Color color)
    {
        foreach (var stop in brush.GradientStops)
        {
            stop.Color = Color.FromArgb(stop.Color.A, color.R, color.G, color.B);
        }
    }

    private static Color ReadableAccent(Color color)
    {
        double textLuminance = Luminance(ButtonText);
        while ((Luminance(color) + 0.05) / (textLuminance + 0.05) < 6.5)
        {
            color = Mix(color, White, 0.16);
        }

        return color;
    }

    private static double Luminance(Color color) =>
        0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);

    private static double Linear(byte channel)
    {
        double value = channel / 255d;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    private static Color Mix(Color from, Color to, double amount) => Rgb(
        (byte)Math.Round(from.R + (to.R - from.R) * amount),
        (byte)Math.Round(from.G + (to.G - from.G) * amount),
        (byte)Math.Round(from.B + (to.B - from.B) * amount));

    private static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(value * 255), 0, 255);

    private static Color Rgb(byte red, byte green, byte blue) => Color.FromArgb(255, red, green, blue);
}
