//TODO: 这个文件需要后续想办法拆出去，这东西应该作为业务而不是框架实现

namespace SilkEngine.Rendering;

/// <summary>Uniform block layout every mesh material shader must declare.</summary>
/// <remarks>
/// The renderer binds the camera block (view-projection matrix) once per frame and the draw block (world matrix and
/// tint) once per draw. The built-in unlit program, the shader uploader and the built-in shaders share these values
/// so a material shader matches the built-in pipeline state and the CPU constant structs.
/// </remarks>
public static class MaterialShaderLayout
{
    /// <summary>Name of the per-frame camera block (one mat4).</summary>
    public const string CameraBlockName = "CameraFrame";

    /// <summary>Binding point of the camera block.</summary>
    public const ushort CameraBinding = 0;

    /// <summary>Size of the camera block in bytes.</summary>
    public const int CameraBlockSizeBytes = 64;

    /// <summary>Name of the per-draw block (one mat4 and one vec4).</summary>
    public const string DrawBlockName = "MeshDraw";

    /// <summary>Binding point of the draw block.</summary>
    public const ushort DrawBinding = 2;

    /// <summary>Size of the draw block in bytes.</summary>
    public const int DrawBlockSizeBytes = 80;

    /// <summary>Creates the block descriptors a material shader pipeline must declare.</summary>
    public static ConstantBlockDesc[] CreateConstantBlocks() =>
        [
            new ConstantBlockDesc(CameraBlockName, CameraBinding, CameraBlockSizeBytes),
            new ConstantBlockDesc(DrawBlockName, DrawBinding, DrawBlockSizeBytes)
        ];
}
