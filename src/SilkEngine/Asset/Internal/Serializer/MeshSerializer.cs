using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Asset.Internal;
using SilkEngine.Asset.Payload;
using SilkEngine.Rendering;

namespace SilkEngine.Asset.Internal.Serializer;

internal sealed record MeshContent(MeshData Data, int TotalBytes);

/// <summary>Runtime mesh serializer: header plus content-addressed artifact, no sidecar or source read.</summary>
internal sealed class MeshSerializer : AssetSerializerBase<MeshContent, Mesh>
{
    public override AssetTypeId Type => AssetTypeIds.Mesh;

    protected override MeshContent LoadData(in AssetLoadSource source)
    {
        MeshData data = DecodeHeader<MeshData>(in source);
        int indexElementSize = IndexElementSize(data, source.ProjectPath);
        int totalBytes = Validate(data, indexElementSize, source.ProjectPath);
        return new MeshContent(data, totalBytes);
    }

    protected override IAssetPayload CreatePayload(MeshContent data, in AssetLoadSource source)
    {
        byte[] bytes = ReadArtifactPayload(in source, data, data.TotalBytes);
        MeshData mesh = data.Data;

        return new MeshPayload(
            bytes,
            mesh.VertexBytes,
            mesh.IndexBytes,
            mesh.VertexCount,
            mesh.IndexCount,
            mesh.VertexStride,
            mesh.IndexFormat
        );
    }

    protected override Mesh CreateAsset(AssetHandle handle, MeshContent data) =>
        new(handle, data.Data);

    protected override string DescribePayloadSizeMismatch(
        MeshContent data,
        int expectedBytes,
        long actualBytes
    ) =>
        $"expected {expectedBytes} (vertex {data.Data.VertexBytes} + index {data.Data.IndexBytes}).";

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
