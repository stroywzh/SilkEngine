using System.IO;
using SilkEngine.Asset;
using SilkEngine.Core.IO;
using SilkEngine.Editor.Asset.Sidecars;

namespace SilkEngine.Editor.Asset.Importing;

/// <summary>Imports OBJ mesh sources into the project's artifact store and sidecar.</summary>
internal static class MeshImporter
{
    /// <summary>Importer version.</summary>
    public const int ImporterVersion = MeshSidecar.CurrentImporterVersion;

    /// <summary>Imports the source OBJ with the default settings.</summary>
    public static AssetImportResult Import(string sourcePath) =>
        Import(sourcePath, ProjectLayout.FromSourcePath(sourcePath), force: false);

    /// <summary>Imports the source OBJ; <paramref name="force"/> skips the up-to-date check.</summary>
    public static AssetImportResult Import(string sourcePath, ProjectLayout layout, bool force)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(layout);

        string fullSourcePath = Path.GetFullPath(sourcePath);
        if (!File.Exists(fullSourcePath))
            throw new FileNotFoundException(
                $"Source OBJ not found: '{sourcePath}'.",
                fullSourcePath
            );

        string sourceName = Path.GetFileName(fullSourcePath);
        string sourceHash = ContentHash.Sha256(fullSourcePath);
        string sidecarPath = SidecarPath.ForSource(fullSourcePath);

        MeshSidecar? existing = LoadExisting(sidecarPath, out string? sidecarWarning);
        if (
            !force
            && existing is not null
            && IsUpToDate(existing, layout, sourceName, sourceHash)
        )
        {
            return new AssetImportResult(
                fullSourcePath,
                sidecarPath,
                "mesh",
                existing.ToString(),
                Changed: false
            );
        }

        ObjMesh mesh = ObjMeshParser.Parse(fullSourcePath);
        byte[] artifactBytes = new byte[mesh.VertexData.Length + mesh.IndexData.Length];
        Buffer.BlockCopy(mesh.VertexData, 0, artifactBytes, 0, mesh.VertexData.Length);
        Buffer.BlockCopy(
            mesh.IndexData,
            0,
            artifactBytes,
            mesh.VertexData.Length,
            mesh.IndexData.Length
        );

        // Order: materialize the artifact before writing the sidecar, so the sidecar never points at missing bytes.
        ArtifactRef artifact = ArtifactStore.Write(layout.Library, artifactBytes);

        // A GUID is generated only when no usable one exists: reimports and importer upgrades keep the identity.
        string guid =
            existing is not null
            && AssetGuid.TryParse(existing.Guid, out AssetGuid existingGuid)
            && existingGuid.IsValid
                ? existingGuid.ToString()
                : AssetGuidFactory.NewText();

        var sidecar = new MeshSidecar
        {
            Source = sourceName,
            SourceHash = sourceHash,
            Guid = guid,
            Artifact = artifact,
            VertexCount = mesh.VertexCount,
            IndexCount = mesh.IndexCount,
            VertexStride = mesh.VertexStride,
            IndexFormat = mesh.IndexFormat,
            VertexBytes = mesh.VertexData.Length,
            IndexBytes = mesh.IndexData.Length,
        };

        MeshSidecar.Store.Write(sidecarPath, sidecar);

        return new AssetImportResult(
            fullSourcePath,
            sidecarPath,
            "mesh",
            sidecar.ToString(),
            Changed: true,
            Warnings: sidecarWarning is null ? null : [sidecarWarning]
        );
    }

    // A missing or corrupt sidecar both mean "reimport": that is the importer's policy, not reader tolerance.
    private static MeshSidecar? LoadExisting(string sidecarPath, out string? warning)
    {
        warning = null;
        if (!File.Exists(sidecarPath))
            return null;

        try
        {
            return MeshSidecar.Store.Read(sidecarPath);
        }
        catch (InvalidDataException error)
        {
            warning = $"existing sidecar was unreadable and is rebuilt ({error.Message})";
            return null;
        }
    }

    private static bool IsUpToDate(
        MeshSidecar existing,
        ProjectLayout layout,
        string sourceName,
        string sourceHash
    )
    {
        return existing.SchemaVersion == MeshSidecar.CurrentSchemaVersion
            && existing.Artifact is { } artifact
            && ArtifactStore.Exists(layout.Library, artifact)
            && AssetGuid.TryParse(existing.Guid, out AssetGuid guid)
            && guid.IsValid
            && string.Equals(existing.Importer, MeshSidecar.ObjImporterName, StringComparison.Ordinal)
            && existing.ImporterVersion == MeshSidecar.CurrentImporterVersion
            && string.Equals(existing.Source, sourceName, StringComparison.Ordinal)
            && string.Equals(existing.SourceHash, sourceHash, StringComparison.OrdinalIgnoreCase);
    }
}
