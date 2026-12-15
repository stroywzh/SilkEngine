using System.IO;
using SilkEngine.Asset;
using SilkEngine.Infrastructure.IO;
using SilkEngine.Editor.Asset.Sidecars;

namespace SilkEngine.Editor.Asset.Importing.Formats.Mesh;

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

        AssetImportPipeline<MeshSidecar> import = AssetImportPipeline<MeshSidecar>.Begin(
            sourcePath,
            "OBJ",
            layout,
            MeshSidecar.Store
        );

        if (
            !force
            && import.Existing is { } existing
            && import.IsCurrent(
                existing,
                MeshSidecar.CurrentSchemaVersion,
                MeshSidecar.ObjImporterName,
                MeshSidecar.CurrentImporterVersion
            )
        )
        {
            return import.Current(existing);
        }

        ObjMesh mesh = ObjMeshParser.Parse(import.FullSourcePath);
        byte[] artifactBytes = new byte[mesh.VertexData.Length + mesh.IndexData.Length];
        Buffer.BlockCopy(mesh.VertexData, 0, artifactBytes, 0, mesh.VertexData.Length);
        Buffer.BlockCopy(
            mesh.IndexData,
            0,
            artifactBytes,
            mesh.VertexData.Length,
            mesh.IndexData.Length
        );

        return import.Commit(
            artifactBytes,
            (guid, artifact) =>
                new MeshSidecar
                {
                    Source = import.SourceName,
                    SourceHash = import.SourceHash,
                    Guid = guid,
                    Artifact = artifact,
                    VertexCount = mesh.VertexCount,
                    IndexCount = mesh.IndexCount,
                    VertexStride = mesh.VertexStride,
                    IndexFormat = mesh.IndexFormat,
                    VertexBytes = mesh.VertexData.Length,
                    IndexBytes = mesh.IndexData.Length,
                }
        );
    }
}
