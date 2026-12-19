using System.Runtime.InteropServices;
using SilkEngine.Rendering.BuiltIn;

namespace SilkEngine.Rendering;

/// <summary>Per-frame camera constants read by the built-in unlit mesh shader.</summary>
/// <remarks>
/// The layout mirrors the shader's std140 block exactly (one mat4, 64 B). Changing fields, order or
/// size requires updating the shader and the size assertion in <see cref="BuiltIn.UnlitMeshProgram"/>.
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
public readonly struct CameraFrameConstants
{
    /// <summary>Uniform block name shared with the material shader layout.</summary>
    public const string BlockName = MaterialShaderLayout.CameraBlockName;

    /// <summary>Size of the std140 block in bytes.</summary>
    public const int SizeBytes = MaterialShaderLayout.CameraBlockSizeBytes;

    /// <summary>World-to-clip matrix of the camera (view multiplied by projection).</summary>
    public readonly Float4x4 ViewProjection;

    /// <summary>Creates the per-frame camera block.</summary>
    public CameraFrameConstants(in Float4x4 viewProjection)
    {
        ViewProjection = viewProjection;
    }
}
