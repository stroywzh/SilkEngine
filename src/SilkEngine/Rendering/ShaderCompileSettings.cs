namespace SilkEngine.Rendering;

/// <summary>Render-thread shader compilation budget.</summary>
public static class ShaderCompileSettings
{
    /// <summary>Maximum number of shaders compiled per render frame; 0 or less disables the limit.</summary>
    public static int MaxCompilesPerFrame = 1;
}
