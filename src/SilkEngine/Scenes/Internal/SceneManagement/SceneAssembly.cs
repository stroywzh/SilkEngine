using System.Text.Json.Nodes;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Asset.Internal;
using SilkEngine.Serialization.Reflection;

namespace SilkEngine.Scenes;

/// <summary>Shared entity-graph assembly for scene and prefab instantiation.</summary>
/// <remarks>
/// Creates the entities, applies their hierarchy and component data, and pins the referenced assets. The owner
/// (a scene or a prefab instance) takes over the created lists and pins on success; on failure
/// <see cref="Rollback"/> destroys the entities and releases the pins.
/// </remarks>
internal sealed class SceneAssembly
{
    private SceneAssembly(
        List<GameObject> entities,
        Dictionary<int, GameObject> byLocalId,
        Dictionary<AssetHandle, AssetHandle<IAsset>> pins
    )
    {
        Entities = entities;
        ByLocalId = byLocalId;
        Pins = pins;
    }

    /// <summary>Created entities in document order.</summary>
    internal List<GameObject> Entities { get; }

    /// <summary>Created entities by document-local id.</summary>
    internal Dictionary<int, GameObject> ByLocalId { get; }

    /// <summary>Pins owned by this graph; the owner takes them over on success.</summary>
    internal Dictionary<AssetHandle, AssetHandle<IAsset>> Pins { get; }

    /// <summary>Builds the entity graph; on failure the partial result is rolled back before rethrowing.</summary>
    internal static SceneAssembly Assemble(List<EntityData> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);

        var created = new List<GameObject>(entities.Count);
        var byLocalId = new Dictionary<int, GameObject>(entities.Count);
        var pins = new Dictionary<AssetHandle, AssetHandle<IAsset>>();
        var context = new SerializationContext();
        var serializer = new ReflectionSerializer();

        try
        {
            CreateEntities(entities, created, byLocalId, context);
            ApplyHierarchy(entities, byLocalId);
            CreateComponents(entities, byLocalId, serializer, context);
            AssetPinBinder.Apply(created, pins);
            return new SceneAssembly(created, byLocalId, pins);
        }
        catch
        {
            Rollback(created, pins);
            throw;
        }
    }

    /// <summary>Destroys the entities created by this graph and releases its pins.</summary>
    internal void Rollback() => Rollback(Entities, Pins);

    /// <summary>Destroys <paramref name="created"/> in reverse order and disposes <paramref name="pins"/>.</summary>
    internal static void Rollback(
        List<GameObject> created,
        Dictionary<AssetHandle, AssetHandle<IAsset>> pins
    )
    {
        for (int i = created.Count - 1; i >= 0; i--)
        {
            GameObject entity = created[i];
            if (ReferenceEquals(GameObject.Find(entity.Id), entity))
                GameObject.DestroyImmediate(entity);
        }

        created.Clear();

        foreach (AssetHandle<IAsset> pin in pins.Values)
            pin.Dispose();

        pins.Clear();
    }

    private static void CreateEntities(
        List<EntityData> entities,
        List<GameObject> created,
        Dictionary<int, GameObject> byLocalId,
        SerializationContext context
    )
    {
        foreach (EntityData entity in entities)
        {
            GameObject gameObject = GameObject.Create();
            created.Add(gameObject);
            byLocalId.Add(entity.LocalId, gameObject);
            context.MapEntity(entity.LocalId, gameObject);
        }
    }

    private static void ApplyHierarchy(
        List<EntityData> entities,
        Dictionary<int, GameObject> byLocalId
    )
    {
        foreach (EntityData entity in entities)
        {
            GameObject gameObject = byLocalId[entity.LocalId];
            if (entity.Parent >= 0)
            {
                gameObject.Transform.SetParent(
                    byLocalId[entity.Parent].Transform,
                    keepWorldPosition: false
                );
            }

            gameObject.SetActive(entity.Active);
        }
    }

    /// <summary>Creates every component of the graph, then applies its document fields.</summary>
    /// <remarks>
    /// <para>Creation is one pass over all entities, so a field can reference any component created by this graph
    /// regardless of entity or component order. Fields are applied in a second pass.</para>
    /// <para>Limitation: <c>Awake</c>/<c>OnEnable</c> run when the component is attached, before any field is
    /// applied. Those hooks therefore observe default field values; initialisation that depends on serialized
    /// state must use <c>Start</c> or later.</para>
    /// </remarks>
    private static void CreateComponents(
        List<EntityData> entities,
        Dictionary<int, GameObject> byLocalId,
        ReflectionSerializer serializer,
        SerializationContext context
    )
    {
        var created = new List<(Component Component, JsonObject Data, int LocalId)>();

        foreach (EntityData entity in entities)
        {
            GameObject gameObject = byLocalId[entity.LocalId];

            foreach (KeyValuePair<string, JsonObject> componentData in entity.Components)
            {
                Component component = ComponentTypeRegistry.Create(
                    gameObject,
                    componentData.Key
                );

                created.Add((component, componentData.Value, entity.LocalId));
            }
        }

        foreach ((Component component, JsonObject data, int localId) in created)
        {
            if (component is Transform transform)
            {
                ApplyTransform(transform, data, localId);
                continue;
            }

            serializer.ReadInto(component, data, context);
        }
    }

    private static void ApplyTransform(
        Transform transform,
        JsonObject data,
        int localId
    )
    {
        string path = $"entity {localId} transform";

        if (TryGetProperty(data, "position", out JsonNode? position))
        {
            float[] values = ReadComponents(position!, 3, $"{path}.position");
            transform.LocalPosition = new Vector3(values[0], values[1], values[2]);
        }

        if (TryGetProperty(data, "rotation", out JsonNode? rotation))
        {
            float[] values = ReadComponents(rotation!, 4, $"{path}.rotation");
            transform.LocalRotation = new Quaternion(values[0], values[1], values[2], values[3]);
        }

        if (TryGetProperty(data, "scale", out JsonNode? scale))
        {
            float[] values = ReadComponents(scale!, 3, $"{path}.scale");
            transform.LocalScale = new Vector3(values[0], values[1], values[2]);
        }
    }

    private static bool TryGetProperty(JsonObject json, string name, out JsonNode? node)
    {
        if (json.TryGetPropertyValue(name, out node))
            return true;

        foreach (KeyValuePair<string, JsonNode?> property in json)
        {
            if (string.Equals(property.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                node = property.Value;
                return true;
            }
        }

        node = null;
        return false;
    }

    private static float[] ReadComponents(JsonNode node, int count, string path)
    {
        if (node is not JsonArray array)
            throw new InvalidDataException($"Scene data at '{path}' must be a JSON array.");

        if (array.Count != count)
        {
            throw new InvalidDataException(
                $"Scene data at '{path}' must have {count} components, found {array.Count}."
            );
        }

        var values = new float[count];
        for (int i = 0; i < count; i++)
        {
            if (
                array[i] is not JsonValue value
                || !value.TryGetValue(out double number)
                || !float.IsFinite((float)number)
            )
            {
                throw new InvalidDataException(
                    $"Scene data at '{path}[{i}]' must be a finite number."
                );
            }

            values[i] = (float)number;
        }

        return values;
    }
}
