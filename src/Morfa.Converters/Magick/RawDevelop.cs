// Developing a photo (a camera RAW, or any picture): exposure, temperature and tint, contrast, saturation, shadows,
// highlights and sharpness, applied in a fixed order so the same settings always give the same picture.
// The window (DevelopWindow) shows a small preview through this same code, so what is seen is what is saved.

using ImageMagick;

namespace Morfa.Converters.Magick;

/// <summary>The adjustments of the develop window, each 0 when untouched.</summary>
internal sealed record DevelopSettings
{
    /// <summary>Exposure in stops (-3..+3): +1 doubles the light.</summary>
    public double Exposure { get; init; }

    /// <summary>Warmer (+) or cooler (-) white balance, -100..100.</summary>
    public double Temperature { get; init; }

    /// <summary>Greener (+) or more magenta (-), -100..100.</summary>
    public double Tint { get; init; }

    /// <summary>More (+) or less (-) contrast, -100..100.</summary>
    public double Contrast { get; init; }

    /// <summary>More (+) or less (-) colour, -100..100 (-100 is black and white).</summary>
    public double Saturation { get; init; }

    /// <summary>Lifts (-) or deepens (+) the dark tones, -100..100.</summary>
    public double Shadows { get; init; }

    /// <summary>Recovers (+) or blows (-) the bright tones, -100..100.</summary>
    public double Highlights { get; init; }

    /// <summary>Sharpening, 0..100.</summary>
    public double Sharpness { get; init; }

    public bool IsNeutral =>
        Exposure == 0 && Temperature == 0 && Tint == 0 && Contrast == 0 && Saturation == 0
        && Shadows == 0 && Highlights == 0 && Sharpness == 0;
}

internal static class RawDevelop
{
    /// <summary>Largest side of a developed picture, to keep a huge RAW scan reasonable.</summary>
    public const int MaxSide = 16_384;

    /// <summary>Applies the settings to <paramref name="image"/> in place, in a fixed order.</summary>
    public static void Apply(MagickImage image, DevelopSettings settings)
    {
        if (image.Width > MaxSide || image.Height > MaxSide)
            image.Resize(new MagickGeometry(MaxSide, MaxSide) { IgnoreAspectRatio = false, Greater = true });

        if (settings.Exposure != 0)
            image.Evaluate(Channels.RGB, EvaluateOperator.Multiply, Math.Pow(2, Math.Clamp(settings.Exposure, -3, 3)));

        // White balance: warmer is more red and less blue; tint moves green against magenta.
        if (settings.Temperature != 0 || settings.Tint != 0)
        {
            var warm = Math.Clamp(settings.Temperature, -100, 100) / 100;
            var green = Math.Clamp(settings.Tint, -100, 100) / 100;
            image.Evaluate(Channels.Red, EvaluateOperator.Multiply, 1 + 0.3 * warm);
            image.Evaluate(Channels.Blue, EvaluateOperator.Multiply, 1 - 0.3 * warm);
            image.Evaluate(Channels.Green, EvaluateOperator.Multiply, 1 + 0.2 * green);
        }

        // Tone: shadows lift through the gamma, highlights recover through the white point.
        if (settings.Shadows != 0 || settings.Highlights != 0)
        {
            var shadows = Math.Clamp(settings.Shadows, -100, 100);
            var highlights = Math.Clamp(settings.Highlights, -100, 100);
            // A gamma above 1 lifts the dark tones (ImageMagick's level gamma raises midtones when it grows).
            var gamma = Math.Clamp(1 + shadows / 150, 0.2, 5);
            var white = (byte)Math.Clamp(Quantum.Max * (1 - highlights / 250.0), 1, Quantum.Max);
            image.Level(0, white, gamma);
        }

        if (settings.Contrast != 0)
            image.BrightnessContrast(new Percentage(0), new Percentage(Math.Clamp(settings.Contrast, -100, 100)));

        if (settings.Saturation != 0)
            image.Modulate(new Percentage(100), new Percentage(Math.Clamp(100 + settings.Saturation, 0, 200)), new Percentage(100));

        if (settings.Sharpness > 0)
            image.UnsharpMask(0, 1, 0.5 + Math.Clamp(settings.Sharpness, 0, 100) / 100, 0.05);

        image.Strip();
    }
}
