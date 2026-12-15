namespace SilkEngine.Asset.DataStructure;

/// <summary>Shader document: the GLSL source of the vertex and fragment stages.</summary>
/// <remarks>Text only; the editor stores it and does not compile it. Device compilation belongs to the render side.</remarks>
public sealed class ShaderData
{
    /// <summary>GLSL source of the vertex stage.</summary>
    public string VertexSource { get; init; } = string.Empty;

    /// <summary>GLSL source of the fragment stage.</summary>
    public string FragmentSource { get; init; } = string.Empty;
}
