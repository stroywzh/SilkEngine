using System.Runtime.ExceptionServices;
using SilkEngine.Rendering.Abstraction;

namespace SilkEngine.Rendering.Assets;

/// <summary>Runtime binding of one uploaded mesh: the mesh asset and its two device buffers.</summary>
public sealed class MeshBinding : IMeshBinding
{
    /// <summary>The uploaded mesh asset.</summary>
    public required Mesh Mesh { get; init; }

    /// <summary>Device vertex buffer owned by this binding.</summary>
    public required BufferHandle VertexBuffer { get; init; }

    /// <summary>Device index buffer owned by this binding.</summary>
    public required BufferHandle IndexBuffer { get; init; }

    /// <summary>Number of indices to draw.</summary>
    public int IndexCount => Mesh.IndexCount;

    /// <summary>Element format of the index buffer.</summary>
    public IndexFormat IndexFormat => Mesh.IndexFormat;

    /// <summary>Bytes per vertex.</summary>
    public int VertexStride => Mesh.VertexStride;

    /// <summary>Concrete binding type.</summary>
    public Type BindingType => typeof(MeshBinding);

    /// <summary>Destroys both device buffers; called on the render thread.</summary>
    /// <remarks>A failing destroy does not stop the other buffer from being released; the first failure is
    /// rethrown after both attempts.</remarks>
    public void Destroy(IRenderDevice device)
    {
        Exception? firstFailure = null;

        try
        {
            if (VertexBuffer.Id != 0)
                device.DestroyBuffer(VertexBuffer);
        }
        catch (Exception error)
        {
            firstFailure = error;
        }

        try
        {
            if (IndexBuffer.Id != 0)
                device.DestroyBuffer(IndexBuffer);
        }
        catch (Exception error)
        {
            firstFailure ??= error;
        }

        if (firstFailure is not null)
            ExceptionDispatchInfo.Capture(firstFailure).Throw();
    }
}
