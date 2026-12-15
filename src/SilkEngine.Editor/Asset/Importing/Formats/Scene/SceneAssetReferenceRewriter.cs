using System.Text.Json.Nodes;
using SilkEngine.Asset.DataStructure;

namespace SilkEngine.Editor.Asset.Importing.Formats.Scene;

/// <summary>Rewrites scene source asset references into the runtime identities the artifact stores.</summary>
/// <remarks>A source document declares an asset reference as <c>{"assetPath": "Assets/..."}</c>; the importer
/// replaces it with <c>{"asset": "&lt;guid&gt;"}</c> and records the path-to-identity mapping in the sidecar. The
/// marker object must contain only <c>assetPath</c>. Objects without the marker are left unchanged, so scenes may
/// still carry explicit identities.</remarks>
internal static class SceneAssetReferenceRewriter
{
    /// <summary>Resolves every asset reference marker in the scene's entity graph and returns the path-to-guid
    /// mapping.</summary>
    /// <param name="scene">Scene document whose component references are rewritten.</param>
    /// <param name="layout">Project layout that locates sources and sidecars.</param>
    /// <param name="allowPrefabReferences">Whether entity components may reference prefab assets; prefab documents
    /// pass false to reject nesting.</param>
    /// <exception cref="InvalidDataException">A marker is malformed or references a missing/unimported asset.</exception>
    public static Dictionary<string, string> Resolve(
        SceneData scene,
        ProjectLayout layout,
        bool allowPrefabReferences = true
    ) => Resolve(scene.Entities, layout, allowPrefabReferences);

    /// <summary>Resolves every asset reference marker in an entity graph (scene or prefab) and returns the
    /// path-to-guid mapping.</summary>
    public static Dictionary<string, string> Resolve(
        IEnumerable<EntityData> entities,
        ProjectLayout layout,
        bool allowPrefabReferences = true
    )
    {
        ArgumentNullException.ThrowIfNull(entities);

        var references = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (EntityData entity in entities)
        {
            foreach (KeyValuePair<string, JsonObject> component in entity.Components)
                ResolveNode(component.Value, layout, references, allowPrefabReferences);
        }

        return references;
    }

    private static void ResolveNode(
        JsonNode? node,
        ProjectLayout layout,
        Dictionary<string, string> references,
        bool allowPrefabReferences
    )
    {
        switch (node)
        {
            case JsonObject obj:
                if (obj.TryGetPropertyValue("assetPath", out JsonNode? pathNode))
                {
                    RewriteReference(obj, pathNode, layout, references, allowPrefabReferences);
                    return;
                }

                foreach (KeyValuePair<string, JsonNode?> property in obj)
                    ResolveNode(property.Value, layout, references, allowPrefabReferences);
                break;

            case JsonArray array:
                foreach (JsonNode? item in array)
                    ResolveNode(item, layout, references, allowPrefabReferences);
                break;
        }
    }

    private static void RewriteReference(
        JsonObject reference,
        JsonNode? pathNode,
        ProjectLayout layout,
        Dictionary<string, string> references,
        bool allowPrefabReferences
    )
    {
        if (reference.Count != 1)
            throw new InvalidDataException(
                "Asset reference marker 'assetPath' must be the only property of its object."
            );

        if (
            pathNode is not JsonValue value
            || !value.TryGetValue(out string? path)
            || string.IsNullOrWhiteSpace(path)
        )
            throw new InvalidDataException(
                "Asset reference 'assetPath' must be a non-empty project-relative path."
            );

        ResolvedAssetReference resolved = AssetReferenceResolver.Resolve(layout, path);
        if (!allowPrefabReferences && resolved.Kind == AssetReferenceKind.Prefab)
            throw new InvalidDataException(
                $"Prefab documents cannot reference another prefab ('{path}'); nesting is not supported."
            );

        string guid = resolved.Guid.ToString();
        reference.Remove("assetPath");
        reference["asset"] = guid;
        references[resolved.LogicalPath] = guid;
    }
}
