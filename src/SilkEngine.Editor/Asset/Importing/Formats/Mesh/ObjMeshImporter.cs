using System.IO;
using System.Text;
using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Editor.Asset.Abstractions;
using SilkEngine.Editor.Asset.Sidecars;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Editor.Asset.Importing.Formats.Mesh;

/// <summary>Importer for Wavefront OBJ mesh sources.</summary>
internal sealed class ObjMeshImporter : IAssetImporter
{
    /// <summary>OBJ file extension.</summary>
    public const string ObjExtension = ".obj";

    /// <inheritdoc />
    public string Extension => ObjExtension;

    /// <inheritdoc />
    public AssetReferenceKind ReferenceKind => AssetReferenceKind.Mesh;

    /// <inheritdoc />
    public int ImportPriority => 0;

    /// <inheritdoc />
    public string ReadSidecarGuid(string sidecarPath) => MeshSidecar.Store.Read(sidecarPath).Guid;

    /// <inheritdoc />
    public AssetImportResult Import(string sourcePath, ProjectLayout layout, bool force) =>
        MeshImporter.Import(sourcePath, layout, force);

    /// <inheritdoc />
    public bool TryCreateEntry(
        ProjectLayout layout,
        string sourcePath,
        out AssetTableEntryData entry
    )
    {
        entry = null!;

        string sidecarPath = SidecarPath.ForSource(sourcePath);
        if (!File.Exists(sidecarPath))
        {
            Log.Debug($"Skipping source '{sourcePath}': no sidecar found.");
            return false;
        }

        MeshSidecar sidecar;
        try
        {
            sidecar = MeshSidecar.Store.Read(sidecarPath);
        }
        catch (Exception error) when (error is InvalidDataException or IOException)
        {
            Log.Warning($"Skipping sidecar '{sidecarPath}': {error.Message}");
            return false;
        }

        if (sidecar.Artifact is not { } artifact)
        {
            Log.Warning($"Skipping sidecar '{sidecarPath}': no artifact. Reimport the asset.");
            return false;
        }

        if (!AssetGuid.TryParse(sidecar.Guid, out AssetGuid guid) || !guid.IsValid)
        {
            Log.Warning($"Skipping sidecar '{sidecarPath}': missing or invalid guid.");
            return false;
        }

        string header = Encoding.UTF8.GetString(
            JsonCodec.Encode(sidecar.ToData(), humanReadable: false)
        );

        MeshData data;
        try
        {
            data = JsonCodec.Decode<MeshData>(Encoding.UTF8.GetBytes(header), sidecarPath);
        }
        catch (InvalidDataException error)
        {
            Log.Warning(
                $"Skipping sidecar '{sidecarPath}': unreadable mesh header ({error.Message})."
            );
            return false;
        }

        if (
            data.VertexCount != sidecar.VertexCount
            || data.IndexCount != sidecar.IndexCount
            || data.VertexStride != sidecar.VertexStride
            || data.VertexBytes != sidecar.VertexBytes
            || data.IndexBytes != sidecar.IndexBytes
            || data.IndexFormat != sidecar.IndexFormat
        )
        {
            Log.Warning(
                $"Skipping sidecar '{sidecarPath}': mesh header does not round-trip the sidecar layout."
            );
            return false;
        }

        if (!ImportedArtifact.TryVerifyFile(layout, artifact, sidecarPath, "mesh", out _))
            return false;

        long expectedLength = (long)data.VertexBytes + data.IndexBytes;
        if (artifact.Length != expectedLength)
        {
            Log.Warning(
                $"Skipping sidecar '{sidecarPath}': artifact has {artifact.Length} bytes, "
                    + $"expected {expectedLength}."
            );
            return false;
        }

        string logicalPath = AssetPaths.ToProjectRelative(layout.ProjectRoot, sourcePath);

        entry = new AssetTableEntryData
        {
            Guid = guid.ToString(),
            Type = AssetTypeIds.Mesh.Value,
            Path = logicalPath,
            Artifact = ArtifactStore.RelativePath(artifact.Hash),
            Length = artifact.Length,
            Header = header,
        };
        return true;
    }
}
