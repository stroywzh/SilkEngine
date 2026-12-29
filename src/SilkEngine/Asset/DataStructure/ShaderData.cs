namespace SilkEngine.Asset.DataStructure;

/// <summary>Shader document: OpenGL GLSL source plus optional prebuilt Vulkan SPIR-V and layout metadata.</summary>
/// <remarks>Runtime selects the artifact for its backend; neither side invokes shader compilers at runtime.</remarks>
public sealed class ShaderData
{
    /// <summary>GLSL source of the vertex stage.</summary>
    public string VertexSource { get; init; } = string.Empty;

    /// <summary>GLSL source of the fragment stage.</summary>
    public string FragmentSource { get; init; } = string.Empty;

    /// <summary>Prebuilt SPIR-V module for Vulkan; empty when the shader has no Vulkan artifact.</summary>
    public byte[] VulkanSpirV { get; init; } = [];

    /// <summary>Vertex entry point name in the device artifact.</summary>
    public string VertexEntry { get; init; } = "main";

    /// <summary>Fragment entry point name in the device artifact.</summary>
    public string FragmentEntry { get; init; } = "main";

    /// <summary>Logical interface layout identifier consumed by shader bindings.</summary>
    public string LayoutId { get; init; } = string.Empty;

    /// <summary>Stable fingerprint of the compiled artifacts.</summary>
    public string ArtifactFingerprint { get; init; } = string.Empty;

    /// <summary>Tool version that produced the artifacts.</summary>
    public string CompilerVersion { get; init; } = string.Empty;
}
