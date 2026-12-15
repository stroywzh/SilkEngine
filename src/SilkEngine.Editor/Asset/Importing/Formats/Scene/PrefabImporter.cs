using System.IO;
using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Infrastructure.IO;
using SilkEngine.Editor.Asset.Sidecars;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Editor.Asset.Importing.Formats.Scene;

/// <summary>Imports prefab object graphs (<c>.prefab</c> JSON) into the project's artifact store and sidecar.</summary>
/// <remarks>Prefab documents reuse the scene entity/component shape with exactly one root entity. They may reference
/// ordinary assets by <c>assetPath</c>, but never another prefab (no nesting).</remarks>
internal static class PrefabImporter
{
    /// <summary>Importer version.</summary>
    public const int ImporterVersion = PrefabSidecar.CurrentImporterVersion;

    /// <summary>Imports the prefab source; <paramref name="force"/> skips the up-to-date check.</summary>
    public static AssetImportResult Import(string sourcePath, ProjectLayout layout, bool force)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(layout);

        AssetImportPipeline<PrefabSidecar> import = AssetImportPipeline<PrefabSidecar>.Begin(
            sourcePath,
            "prefab",
            layout,
            PrefabSidecar.Store
        );

        PrefabData prefab;
        try
        {
            prefab = JsonCodec.Decode<PrefabData>(
                File.ReadAllBytes(import.FullSourcePath),
                import.FullSourcePath
            );
        }
        catch (InvalidDataException error)
        {
            throw new InvalidDataException(
                $"Prefab source '{import.FullSourcePath}' is invalid: {error.Message}",
                error
            );
        }

        if (prefab.Entities is null)
            throw new InvalidDataException($"Prefab '{import.FullSourcePath}' has no entity list.");

        int rootLocalId = SceneImporter.ValidateGraph(
            prefab.SchemaVersion,
            PrefabData.CurrentSchemaVersion,
            prefab.NextLocalId,
            prefab.Entities,
            import.FullSourcePath,
            label: "Prefab",
            requireSingleRoot: true
        );

        // Source references use project-relative paths; prefab documents may not reference other prefabs.
        Dictionary<string, string> references = SceneAssetReferenceRewriter.Resolve(
            prefab.Entities,
            layout,
            allowPrefabReferences: false
        );

        if (
            !force
            && import.Existing is { } existing
            && import.IsCurrent(
                existing,
                PrefabSidecar.CurrentSchemaVersion,
                PrefabSidecar.PrefabImporterName,
                PrefabSidecar.CurrentImporterVersion
            )
            && existing.EntityCount == prefab.Entities.Count
            && existing.RootLocalId == rootLocalId
            && import.ReferencesMatch(existing.References, references)
        )
        {
            return import.Current(existing);
        }

        byte[] artifactBytes = JsonCodec.Encode(prefab, humanReadable: false);
        return import.Commit(
            artifactBytes,
            (guid, artifact) =>
                new PrefabSidecar
                {
                    Source = import.SourceName,
                    SourceHash = import.SourceHash,
                    Guid = guid,
                    Artifact = artifact,
                    EntityCount = prefab.Entities.Count,
                    RootLocalId = rootLocalId,
                    References = references,
                }
        );
    }
}
