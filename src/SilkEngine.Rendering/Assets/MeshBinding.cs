using System.Runtime.ExceptionServices;
using SilkEngine;
using SilkEngine.Rendering.Assets;

namespace SilkEngine.Rendering;

/// <summary>Project render resource for one uploaded mesh.</summary>
internal sealed class MeshBinding : IMeshResource
{
    public required Mesh Mesh { get; init; }

    public required BufferHandle VertexBuffer { get; init; }

    public required BufferHandle IndexBuffer { get; init; }

    public int IndexCount => Mesh.IndexCount;

    public IndexFormat IndexFormat => Mesh.IndexFormat;

    public int VertexStride => Mesh.VertexStride;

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
