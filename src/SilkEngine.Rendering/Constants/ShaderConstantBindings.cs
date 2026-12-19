using SilkEngine.Rendering.BuiltIn;

namespace SilkEngine.Rendering;

/// <summary>Constant-binding points used by the built-in shaders.</summary>
public static class ShaderConstantBindings
{
    /// <summary>Per-frame camera constants; the camera block of <see cref="MaterialShaderLayout"/>.</summary>
    public const ushort Frame = MaterialShaderLayout.CameraBinding;

    /// <summary>Per-material constants.</summary>
    public const ushort Material = 1;

    /// <summary>Per-draw constants; the draw block of <see cref="MaterialShaderLayout"/>.</summary>
    public const ushort Draw = MaterialShaderLayout.DrawBinding;
}
