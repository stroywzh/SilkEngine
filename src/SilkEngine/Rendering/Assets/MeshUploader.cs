using SilkEngine.Asset.Payload;


namespace SilkEngine.Rendering.Assets;

/// <summary>Uploads interleaved mesh bytes into device vertex/index buffers; runs on the render thread.</summary>
/// <remarks>The payload is borrowed for this call only; the binding table consumes it after the upload returns.
/// A failed attempt destroys every buffer it already created, so no device resource leaks.</remarks>
internal sealed class MeshUploader : IAssetUploader
{
    /// <inheritdoc />
    public Type AssetType => typeof(Mesh);

    /// <inheritdoc />
    public AssetUploadResult TryUpload(in AssetUploadContext context, out IRuntimeBinding binding)
    {
        binding = null!;

        if (!context.TryGetAsset<Mesh>(out Mesh mesh))
            return AssetUploadResult.Failed;

        // Boundary: the built-in mesh draw path only understands the 32-byte position/normal/uv layout.
        if (mesh.VertexStride != VertexLayouts.Position3Normal3UV2StrideBytes)
        {
            Log.Error(
                $"Mesh {mesh.Guid} has a {mesh.VertexStride} B vertex stride; only "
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

            // Unusable data for this device; the table records a failed upload and leaves the mesh unbound.
            if (error is ArgumentException or NotSupportedException)
            {
                Log.Exception(error);
                return AssetUploadResult.Failed;
            }

            // Device contract failures fail the frame and must not be swallowed.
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
            // Cleanup must not mask the original upload failure.
            Log.Exception(error);
        }
    }
}
