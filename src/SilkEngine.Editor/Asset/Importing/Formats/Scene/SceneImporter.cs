using System.IO;
using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Infrastructure.IO;
using SilkEngine.Editor.Asset.Sidecars;
using SilkEngine.Scenes;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Editor.Asset.Importing.Formats.Scene;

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

        AssetImportPipeline<SceneSidecar> import = AssetImportPipeline<SceneSidecar>.Begin(
            sourcePath,
            "scene",
            layout,
            SceneSidecar.Store
        );

        SceneData scene;
        try
        {
            scene = JsonCodec.Decode<SceneData>(
                File.ReadAllBytes(import.FullSourcePath),
                import.FullSourcePath
            );
        }
        catch (InvalidDataException error)
        {
            throw new InvalidDataException(
                $"Scene source '{import.FullSourcePath}' is invalid: {error.Message}",
                error
            );
        }

        Validate(scene, import.FullSourcePath);

        // Source references use project-relative paths; the artifact stores the sidecar identities they resolve to.
        Dictionary<string, string> references = SceneAssetReferenceRewriter.Resolve(
            scene.Entities,
            layout
        );
        ResolvePrefabPlacements(scene, layout, references);

        if (
            !force
            && import.Existing is { } existing
            && import.IsCurrent(
                existing,
                SceneSidecar.CurrentSchemaVersion,
                SceneSidecar.SceneImporterName,
                SceneSidecar.CurrentImporterVersion
            )
            && import.ReferencesMatch(existing.References, references)
        )
        {
            return import.Current(existing);
        }

        byte[] artifactBytes = JsonCodec.Encode(scene, humanReadable: false);
        return import.Commit(
            artifactBytes,
            (guid, artifact) =>
                new SceneSidecar
                {
                    Source = import.SourceName,
                    SourceHash = import.SourceHash,
                    Guid = guid,
                    Importer = SceneSidecar.SceneImporterName,
                    ImporterVersion = SceneSidecar.CurrentImporterVersion,
                    Artifact = artifact,
                    EntityCount = scene.Entities.Count,
                    References = references,
                }
        );
    }

    /// <summary>Validates the document's ids, parent links and prefab placements strictly; unknown component names only
    /// warn.</summary>
    /// <exception cref="InvalidDataException">The document is inconsistent.</exception>
    internal static void Validate(SceneData scene, string sourcePath)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ComponentTypeRegistry.RegisterDefaults();

        string subject = $"Scene '{sourcePath}'";
        SceneGraphValidator.ValidateScene(
            scene,
            subject,
            PrefabReferenceMode.SourcePath,
            static message => new InvalidDataException(message)
        );
        WarnUnknownComponents(scene.Entities, subject);
    }

    /// <summary>Validates one entity graph (scene or prefab) and returns the single root id when required.</summary>
    /// <exception cref="InvalidDataException">The graph is inconsistent.</exception>
    internal static int ValidateGraph(
        int schemaVersion,
        int expectedSchemaVersion,
        int nextLocalId,
        List<EntityData> entities,
        string sourcePath,
        string label = "Scene",
        bool requireSingleRoot = false
    )
    {
        ArgumentNullException.ThrowIfNull(entities);
        ComponentTypeRegistry.RegisterDefaults();

        string subject = $"{label} '{sourcePath}'";
        int rootLocalId = SceneGraphValidator.ValidateEntityGraph(
            subject,
            schemaVersion,
            expectedSchemaVersion,
            nextLocalId,
            entities,
            static message => new InvalidDataException(message),
            requireSingleRoot
        );
        WarnUnknownComponents(entities, subject);
        return rootLocalId;
    }

    // The editor process does not load every game assembly, so an unknown name is only a warning:
    // the runtime resolves component names when it instantiates the scene or prefab.
    private static void WarnUnknownComponents(List<EntityData> entities, string subject)
    {
        foreach (EntityData entity in entities)
        {
            foreach (string componentName in entity.Components.Keys)
            {
                if (!ComponentTypeRegistry.TryGet(componentName, out _))
                    Log.Warning(
                        $"{subject} entity {entity.LocalId} uses component '{componentName}', "
                            + "which is not registered in this process."
                    );
            }
        }
    }

    private static void ResolvePrefabPlacements(
        SceneData scene,
        ProjectLayout layout,
        Dictionary<string, string> references
    )
    {
        if (scene.Prefabs is not { Count: > 0 } placements)
            return;

        foreach (PrefabInstanceData placement in placements)
        {
            ResolvedAssetReference resolved = AssetReferenceResolver.Resolve(
                layout,
                placement.Prefab,
                AssetReferenceKind.Prefab
            );
            string guid = resolved.Guid.ToString();
            placement.Prefab = guid;
            references[resolved.LogicalPath] = guid;
        }
    }

}
