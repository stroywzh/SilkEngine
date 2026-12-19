namespace SilkEngine.Rendering.BuiltIn;

/// <summary>Color-space conversions shared by the Built-in rendering paths.</summary>
internal static class ColorSpaceConversion
{
    /// <summary>Converts display-space sRGB channels to linear RGB; alpha is left unchanged.</summary>
    internal static Color SrgbToLinear(in Color color) =>
        new(
            ToLinear(color.R),
            ToLinear(color.G),
            ToLinear(color.B),
            color.A
        );

    private static float ToLinear(float channel) =>
        channel <= 0.04045f
            ? channel / 12.92f
            : MathF.Pow((channel + 0.055f) / 1.055f, 2.4f);
}
