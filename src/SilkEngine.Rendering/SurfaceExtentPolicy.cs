namespace SilkEngine.Rendering;

internal static class SurfaceExtentPolicy
{
    internal static (uint W, uint H)? Select(
        (uint W, uint H) drawable,
        (uint W, uint H) current,
        (uint W, uint H) min,
        (uint W, uint H) max
    )
    {
        if (drawable.W == 0 || drawable.H == 0)
            return null;
        var extent =
            current.W == uint.MaxValue
                ? (
                    W: Math.Clamp(drawable.W, min.W, max.W),
                    H: Math.Clamp(drawable.H, min.H, max.H)
                )
                : current;
        return extent.W == 0 || extent.H == 0 ? null : extent;
    }
}
