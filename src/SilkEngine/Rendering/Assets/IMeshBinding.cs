using SilkEngine.Rendering.Abstraction;

namespace SilkEngine.Rendering.Assets;

/// <summary>Binding backed by a mesh: the vertex/index device buffers plus the metadata needed to draw.</summary>
public interface IMeshBinding : IRuntimeBinding
{
    /// <summary>Device vertex buffer owned by this binding.</summary>
    BufferHandle VertexBuffer { get; }

    /// <summary>Device index buffer owned by this binding.</summary>
    BufferHandle IndexBuffer { get; }

    /// <summary>Number of indices to draw.</summary>
    int IndexCount { get; }

    /// <summary>Element format of <see cref="IndexBuffer"/>.</summary>
    IndexFormat IndexFormat { get; }

    /// <summary>Bytes per vertex in <see cref="VertexBuffer"/>.</summary>
    int VertexStride { get; }
}
