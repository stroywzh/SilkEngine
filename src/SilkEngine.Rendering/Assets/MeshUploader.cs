using SilkEngine;
using SilkEngine.Asset.Payload;
using SilkEngine.Rendering.Assets;

namespace SilkEngine.Rendering;

/// <summary>Project uploader for the BuiltIn interleaved position/normal/uv mesh layout.</summary>
internal sealed class MeshUploader : IAssetUploader
{
    public Type AssetType => typeof(Mesh);

    public AssetUploadResult TryUpload(
        in AssetUploadContext context,
        out IRuntimeBinding binding
    )
    {
        binding = null!;
        if (!context.TryGetAsset<Mesh>(out Mesh mesh))
            return AssetUploadResult.Failed;
        if (mesh.VertexStride != VertexLayouts.Position3Normal3UV2StrideBytes)
        {
            Log.Error(
                $"Mesh {mesh.AssetHandle} has a {mesh.VertexStride} B vertex stride; only "
                    + $"{VertexLayouts.Position3Normal3UV2StrideBytes} B position/normal/uv vertices can be drawn."
            );
            return AssetUploadResult.Failed;
        }
        if (!context.TryPeekPayload<MeshPayload>(out MeshPayload payload))
            return AssetUploadResult.Failed;

        BufferHandle vertexBuffer = default;
        BufferHandle indexBuffer = default;
        bool vertexCreated = false;
        bool indexCreated = false;
        try
        {
            ReadOnlyMemory<byte> vertices = payload.Vertices;
            ReadOnlyMemory<byte> indices = payload.Indices;
            vertexBuffer = context.Device.CreateBuffer(
                new BufferDesc(vertices.Length, BufferUsage.Vertex)
            );
            vertexCreated = true;
            context.Device.UpdateBuffer(vertexBuffer, vertices.Span);
            indexBuffer = context.Device.CreateBuffer(
                new BufferDesc(indices.Length, BufferUsage.Index)
            );
            indexCreated = true;
            context.Device.UpdateBuffer(indexBuffer, indices.Span);
        }
        catch (Exception error)
        {
            if (indexCreated)
                DestroyQuietly(context.Device, indexBuffer);
            if (vertexCreated)
                DestroyQuietly(context.Device, vertexBuffer);
            if (error is ArgumentException or NotSupportedException)
            {
                Log.Exception(error);
                return AssetUploadResult.Failed;
            }
            throw;
        }

        binding = new MeshBinding
        {
            Mesh = mesh,
            VertexBuffer = vertexBuffer,
            IndexBuffer = indexBuffer,
        };
        return AssetUploadResult.Uploaded;
    }

    private static void DestroyQuietly(IRenderDevice device, BufferHandle buffer)
    {
        try
        {
            device.DestroyBuffer(buffer);
        }
        catch (Exception error)
        {
            Log.Exception(error);
        }
    }
}
