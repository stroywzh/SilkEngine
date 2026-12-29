namespace SilkEngine.Rendering.Assets;

/// <summary>Render resource behind one mesh: device buffers plus the metadata needed to draw.</summary>
public interface IMeshResource : IRuntimeBinding
{
    /// <summary>Device vertex buffer owned by this resource.</summary>
    BufferHandle VertexBuffer { get; }

    /// <summary>Device index buffer owned by this resource.</summary>
    BufferHandle IndexBuffer { get; }

    /// <summary>Number of indices to draw.</summary>
    int IndexCount { get; }

    /// <summary>Element format of <see cref="IndexBuffer"/>.</summary>
    IndexFormat IndexFormat { get; }

    /// <summary>Bytes per vertex in <see cref="VertexBuffer"/>.</summary>
    int VertexStride { get; }
}
