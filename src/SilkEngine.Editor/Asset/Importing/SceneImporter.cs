using System.IO;
using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Core.IO;
using SilkEngine.Editor.Asset.Sidecars;
using SilkEngine.Scripting;
using SilkEngine.Serialization;

namespace SilkEngine.Editor.Asset.Importing;

/// <summary>Imports scene documents (<c>.scene</c> JSON) into the project's artifact store and sidecar.</summary>
/// <remarks>The source document uses the runtime <see cref="SceneData"/> shape; the artifact stores the same
/// document as compact JSON, which the runtime scene serializer decodes.</remarks>
internal static class SceneImporter
{
    /// <summary>Imports the source scene with the default settings.</summary>
    public static AssetImportResult Import(string sourcePath) =>
        Import(sourcePath, ProjectLayout.FromSourcePath(sourcePath), force: false);

    /// <summary>Imports the source scene; <paramref name="force"/> skips the up-to-date check.</summary>
    public static AssetImportResult Import(string sourcePath, ProjectLayout layout, bool force)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(layout);

        string fullSourcePath = Path.GetFullPath(sourcePath);
        if (!File.Exists(fullSourcePath))
            throw new FileNotFoundException(
                $"Source scene not found: '{sourcePath}'.",
                fullSourcePath
            );

        string sourceName = Path.GetFileName(fullSourcePath);
        string sourceHash = ContentHash.Sha256(fullSourcePath);
        string sidecarPath = SidecarPath.ForSource(fullSourcePath);

        SceneSidecar? existing = LoadExisting(sidecarPath, out string? sidecarWarning);
        if (
            !force
            && existing is not null
            && IsUpToDate(existing, layout, sourceName, sourceHash)
        )
        {
            return new AssetImportResult(
                fullSourcePath,
                sidecarPath,
                "scene",
                existing.ToString(),
                Changed: false
            );
        }

        SceneData scene;
        try
        {
            scene = JsonCodec.Decode<SceneData>(
                File.ReadAllBytes(fullSourcePath),
                fullSourcePath
            );
        }
        catch (InvalidDataException error)
        {
            throw new InvalidDataException(
                $"Scene source '{fullSourcePath}' is invalid: {error.Message}",
                error
            );
        }

        Validate(scene, fullSourcePath);

        // Order: materialize the artifact before writing the sidecar, so the sidecar never points at missing bytes.
        byte[] artifactBytes = JsonCodec.Encode(scene, humanReadable: false);
        ArtifactRef artifact = ArtifactStore.Write(layout.Library, artifactBytes);

        // A GUID is generated only when no usable one exists: reimports keep the identity.
        string guid =
            existing is not null
            && AssetGuid.TryParse(existing.Guid, out AssetGuid existingGuid)
            && existingGuid.IsValid
                ? existingGuid.ToString()
                : AssetGuidFactory.NewText();

        var sidecar = new SceneSidecar
        {
            Source = sourceName,
            SourceHash = sourceHash,
            Guid = guid,
            Importer = SceneSidecar.SceneImporterName,
            ImporterVersion = SceneSidecar.CurrentImporterVersion,
            Artifact = artifact,
            EntityCount = scene.Entities.Count,
        };

        SceneSidecar.Store.Write(sidecarPath, sidecar);

        return new AssetImportResult(
            fullSourcePath,
            sidecarPath,
            "scene",
            sidecar.ToString(),
            Changed: true,
            Warnings: sidecarWarning is null ? null : [sidecarWarning]
        );
    }

    /// <summary>Validates the document's ids and parent links strictly; unknown component names only warn.</summary>
    /// <exception cref="InvalidDataException">The document is inconsistent.</exception>
    internal static void Validate(SceneData scene, string sourcePath)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(scene.Entities);
        ComponentTypeRegistry.RegisterDefaults();

        if (scene.SchemaVersion != SceneData.CurrentSchemaVersion)
            throw new InvalidDataException(
                $"Scene '{sourcePath}' uses unsupported schemaVersion {scene.SchemaVersion} "
                    + $"(expected {SceneData.CurrentSchemaVersion})."
            );

        if (scene.NextLocalId < 0)
            throw new InvalidDataException(
                $"Scene '{sourcePath}' has negative nextLocalId {scene.NextLocalId}."
            );

        var declared = new Dictionary<int, EntityData>(scene.Entities.Count);
        foreach (EntityData entity in scene.Entities)
        {
            ArgumentNullException.ThrowIfNull(entity.Components);

            if (entity.LocalId < 0 || entity.LocalId >= scene.NextLocalId)
                throw new InvalidDataException(
                    $"Scene '{sourcePath}' entity id {entity.LocalId} is outside [0, {scene.NextLocalId})."
                );

            if (!declared.TryAdd(entity.LocalId, entity))
                throw new InvalidDataException(
                    $"Scene '{sourcePath}' reuses local entity id {entity.LocalId}."
                );
        }

        foreach (EntityData entity in scene.Entities)
        {
            if (entity.Parent != -1 && !declared.ContainsKey(entity.Parent))
                throw new InvalidDataException(
                    $"Scene '{sourcePath}' entity {entity.LocalId} references missing parent {entity.Parent}."
                );

            var visited = new HashSet<int>();
            for (int current = entity.LocalId; current != -1; )
            {
                if (!visited.Add(current))
                    throw new InvalidDataException(
                        $"Scene '{sourcePath}' entity {entity.LocalId} has a cyclic parent chain."
                    );

                current = declared[current].Parent;
            }

            // The editor process does not load every game assembly, so an unknown name is only a warning:
            // the runtime resolves component names when it instantiates the scene.
            foreach (string componentName in entity.Components.Keys)
            {
                if (!ComponentTypeRegistry.TryGet(componentName, out _))
                    Log.Warning(
                        $"Scene '{sourcePath}' entity {entity.LocalId} uses component '{componentName}', "
                            + "which is not registered in this process."
                    );
            }
        }
    }

    // A missing or corrupt sidecar both mean "reimport": that is the importer's policy, not reader tolerance.
    private static SceneSidecar? LoadExisting(string sidecarPath, out string? warning)
    {
        warning = null;
        if (!File.Exists(sidecarPath))
            return null;

        try
        {
            return SceneSidecar.Store.Read(sidecarPath);
        }
        catch (InvalidDataException error)
        {
            warning = $"existing sidecar was unreadable and is rebuilt ({error.Message})";
            return null;
        }
    }

    private static bool IsUpToDate(
        SceneSidecar existing,
        ProjectLayout layout,
        string sourceName,
        string sourceHash
    )
    {
        return existing.SchemaVersion == SceneSidecar.CurrentSchemaVersion
            && existing.Artifact is { } artifact
            && ArtifactStore.Exists(layout.Library, artifact)
            && AssetGuid.TryParse(existing.Guid, out AssetGuid guid)
            && guid.IsValid
            && string.Equals(
                existing.Importer,
                SceneSidecar.SceneImporterName,
                StringComparison.Ordinal
            )
            && existing.ImporterVersion == SceneSidecar.CurrentImporterVersion
            && string.Equals(existing.Source, sourceName, StringComparison.Ordinal)
            && string.Equals(existing.SourceHash, sourceHash, StringComparison.OrdinalIgnoreCase);
    }
}
