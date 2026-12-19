using System.Runtime.InteropServices;
using SilkEngine.Rendering.BuiltIn;

namespace SilkEngine.Rendering;

/// <summary>Per-draw constants read by the built-in unlit mesh shader: world matrix and tint.</summary>
/// <remarks>
/// The layout mirrors the shader's std140 block exactly (one mat4 plus one vec4, 80 B). Changing fields,
/// order or size requires updating the shader and the size assertion in <see cref="BuiltIn.UnlitMeshProgram"/>.
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
public readonly struct MeshDrawConstants
{
    /// <summary>Uniform block name shared with the material shader layout.</summary>
    public const string BlockName = MaterialShaderLayout.DrawBlockName;

    /// <summary>Size of the std140 block in bytes.</summary>
    public const int SizeBytes = MaterialShaderLayout.DrawBlockSizeBytes;

    /// <summary>Local-to-world matrix of the drawn mesh.</summary>
    public readonly Float4x4 World;

    /// <summary>Fragment tint and alpha.</summary>
    public readonly Color Tint;

    /// <summary>Creates the per-draw block.</summary>
    public MeshDrawConstants(in Float4x4 world, Color tint)
    {
        World = world;
        Tint = tint;
    }
}
