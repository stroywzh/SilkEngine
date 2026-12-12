using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Rendering.Abstraction;

namespace SilkEngine;

/// <summary>Runtime mesh asset: vertex and index metadata for the uploaded geometry.</summary>
public sealed class Mesh : AssetBase
{
    /// <inheritdoc />
    public override string AssetTypeName => AssetConstants.MeshAssetName;

    /// <summary>Creates a mesh bound to its store-issued handle and carrying the given content.</summary>
    internal Mesh(AssetHandle handle, MeshData data)
        : base(handle)
    {
        Data = data;
    }

    /// <summary>Mesh content validated from the table header.</summary>
    internal MeshData Data { get; }

    /// <summary>Number of vertices in the vertex buffer.</summary>
    public int VertexCount => Data.VertexCount;

    /// <summary>Number of indices in the index buffer.</summary>
    public int IndexCount => Data.IndexCount;

    /// <summary>Bytes per vertex.</summary>
    public int VertexStride => Data.VertexStride;

    /// <summary>Element format of the index buffer.</summary>
    public IndexFormat IndexFormat => Data.IndexFormat;
}
