namespace SilkEngine.Asset.DataStructure;

/// <summary>Material document: one shader reference, a base color and an optional main texture.</summary>
/// <remarks>The runtime artifact stores asset identities as canonical GUID text; the editor source document uses
/// project-relative paths and resolves them to those identities during import.</remarks>
public sealed class MaterialData
{
    /// <summary>Identity of the shader asset this material uses.</summary>
    public string Shader { get; init; } = string.Empty;

    /// <summary>RGBA base color tint authored in sRGB display space, four finite components.</summary>
    public float[] BaseColor { get; init; } = [1f, 1f, 1f, 1f];

    /// <summary>Identity of the optional main texture; empty means the material is untextured.</summary>
    public string MainTexture { get; init; } = string.Empty;
}
