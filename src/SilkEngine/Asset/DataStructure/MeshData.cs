using SilkEngine.Rendering.Abstraction;

namespace SilkEngine.Asset.DataStructure;

/// <summary>Mesh content: interleaved position/normal/uv vertices plus the index layout.</summary>
/// <remarks>The artifact stores the vertex bytes followed by the index bytes; the counts, stride and byte
/// sizes here are the contract the runtime validates against.</remarks>
internal sealed class MeshData
{
    /// <summary>Number of vertices in the vertex buffer.</summary>
    public int VertexCount { get; init; }

    /// <summary>Number of indices in the index buffer.</summary>
    public int IndexCount { get; init; }

    /// <summary>Bytes per vertex; the built-in layout is 32 (position + normal + uv).</summary>
    public int VertexStride { get; init; }

    /// <summary>Total vertex section size in bytes.</summary>
    public int VertexBytes { get; init; }

    /// <summary>Total index section size in bytes.</summary>
    public int IndexBytes { get; init; }

    /// <summary>Element format of the index section.</summary>
    public IndexFormat IndexFormat { get; init; }
}
