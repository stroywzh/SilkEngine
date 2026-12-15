using System.IO;
using System.Text;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Asset.Payload;
using SilkEngine.Rendering;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Asset.Internal.Serializer;

/// <summary>Runtime mesh serializer: header plus content-addressed artifact, no sidecar or source read.</summary>
internal sealed class MeshSerializer : IAssetSerializer
{
    public AssetTypeId Type => AssetTypeIds.Mesh;

    public Type AssetClrType => typeof(Mesh);

    // Thread-pool thread only: reads the table header and streams the artifact into a pooled buffer, then returns
    // a draft; the engine registers and binds it.
    public AssetDraft Deserialize(in AssetLoadSource source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source.ProjectPath);

        if (string.IsNullOrEmpty(source.Header))
        {
            throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Mesh header missing for '{source.ProjectPath}'. Reimport the asset."
            );
        }

        if (string.IsNullOrEmpty(source.ArtifactPath) || !File.Exists(source.ArtifactPath))
        {
            throw new AssetLoadException(
                AssetLoadFailure.ArtifactMissing,
                $"Mesh artifact missing for '{source.ProjectPath}'. Reimport the asset."
            );
        }

        MeshData data;
        try
        {
            data = JsonCodec.Decode<MeshData>(
                Encoding.UTF8.GetBytes(source.Header),
                source.ProjectPath
            );
        }
        catch (InvalidDataException error)
        {
            throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Mesh header for '{source.ProjectPath}' is invalid: {error.Message}",
                error
            );
        }

        int indexElementSize = IndexElementSize(data, source.ProjectPath);
        int totalBytes = Validate(data, indexElementSize, source.ProjectPath);

        byte[] bytes = PayloadPool.Rent(totalBytes);
        try
        {
            using var stream = new FileStream(
                source.ArtifactPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read
            );

            long length = stream.Length;
            if (length != totalBytes)
            {
                throw new AssetLoadException(
                    AssetLoadFailure.DeserializeFailed,
                    $"Mesh payload for '{source.ProjectPath}' has {length} bytes, "
                        + $"expected {totalBytes} (vertex {data.VertexBytes} + index {data.IndexBytes})."
                );
            }

            stream.ReadExactly(bytes.AsSpan(0, totalBytes));
        }
        catch (AssetLoadException)
        {
            PayloadPool.Return(bytes);
            throw;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            PayloadPool.Return(bytes);
            throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Mesh artifact for '{source.ProjectPath}' cannot be read: {error.Message}",
                error
            );
        }

        var payload = new MeshPayload(
            bytes,
            data.VertexBytes,
            data.IndexBytes,
            data.VertexCount,
            data.IndexCount,
            data.VertexStride,
            data.IndexFormat
        );

        return new AssetDraft(payload)
        {
            AssetFactory = handle => new Mesh(handle, data),
        };
    }

    private static int IndexElementSize(MeshData data, string projectPath) =>
        data.IndexFormat switch
        {
            IndexFormat.UInt16 => sizeof(ushort),
            IndexFormat.UInt32 => sizeof(uint),
            _ => throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Mesh header for '{projectPath}' uses unsupported index format '{data.IndexFormat}'."
            ),
        };

    private static int Validate(MeshData data, int indexElementSize, string projectPath)
    {
        if (data.VertexCount <= 0 || data.IndexCount <= 0)
        {
            throw Invalid(
                projectPath,
                $"vertex count {data.VertexCount} and index count {data.IndexCount} must be positive"
            );
        }

        if (data.VertexStride <= 0)
        {
            throw Invalid(projectPath, $"vertex stride {data.VertexStride} must be positive");
        }

        long expectedVertexBytes = (long)data.VertexCount * data.VertexStride;
        if (data.VertexBytes != expectedVertexBytes)
        {
            throw Invalid(
                projectPath,
                $"vertex bytes {data.VertexBytes} do not match {data.VertexCount} vertices "
                    + $"of {data.VertexStride} bytes"
            );
        }

        long expectedIndexBytes = (long)data.IndexCount * indexElementSize;
        if (data.IndexBytes != expectedIndexBytes)
        {
            throw Invalid(
                projectPath,
                $"index bytes {data.IndexBytes} do not match {data.IndexCount} indices "
                    + $"of {indexElementSize} bytes"
            );
        }

        long total = expectedVertexBytes + expectedIndexBytes;
        if (total <= 0 || total > int.MaxValue)
        {
            throw Invalid(projectPath, $"total payload size {total} bytes is out of range");
        }

        return (int)total;
    }

    private static AssetLoadException Invalid(string projectPath, string reason) =>
        new(
            AssetLoadFailure.DeserializeFailed,
            $"Mesh header for '{projectPath}' is invalid: {reason}. Reimport the asset."
        );
}
