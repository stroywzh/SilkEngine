using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json.Nodes;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Core.AssetSystem.Runtime;
using SilkEngine.Runtime;
using SilkEngine.Serialization.Reflection;

namespace SilkEngine.Scripting;

/// <summary>Loads scene assets and instantiates their entities into the running engine.</summary>
/// <remarks>
/// <para>Instantiation, loading and unloading are main-thread operations: the engine's object store is not safe to
/// touch elsewhere. <see cref="Load"/> and <see cref="Instantiate"/> throw when called from another thread;
/// <see cref="LoadAsync"/> decodes on the asset pipeline and posts instantiation to the main loop's
/// synchronization context.</para>
/// <para><see cref="LoadAsync"/> can only complete while the engine main loop is running: before it starts there is
/// no main-thread context to post to, and awaiting from inside a frame completes on a later frame. Never block the
/// main thread on it.</para>
/// <para>The runtime only reads scenes; scene documents are authored and imported by the editor.</para>
/// </remarks>
public static class SceneManager
{
    private static readonly ConcurrentDictionary<Type, FieldInfo[]> s_assetRefFields = new();

    /// <summary>Loads and instantiates the scene at <paramref name="sourcePath"/>.</summary>
    /// <param name="sourcePath">Project-relative logical path of the scene source, for example
    /// <c>Assets/Scenes/Test.scene</c>.</param>
    /// <exception cref="InvalidOperationException">Called from a thread other than the main loop thread.</exception>
    /// <exception cref="AssetLoadException">The table has no entry for the path or the artifact is unreadable.</exception>
    /// <exception cref="InvalidDataException">The scene document is inconsistent.</exception>
    public static SceneInstance Load(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        RequireMainThread(nameof(Load));
        return LoadAndInstantiate(Assets.Load<Scene>(sourcePath));
    }

    /// <summary>Loads and instantiates the scene with the given identity.</summary>
    /// <exception cref="InvalidOperationException">Called from a thread other than the main loop thread.</exception>
    /// <exception cref="AssetLoadException">The table has no entry for the identity or the artifact is unreadable.</exception>
    /// <exception cref="InvalidDataException">The scene document is inconsistent.</exception>
    public static SceneInstance Load(AssetGuid guid)
    {
        if (!guid.IsValid)
            throw new ArgumentException("Asset guid must be valid.", nameof(guid));

        RequireMainThread(nameof(Load));
        return LoadAndInstantiate(Assets.Load<Scene>(guid));
    }

    /// <summary>Loads a scene without blocking and instantiates it on the main loop thread.</summary>
    /// <param name="sourcePath">Project-relative logical path of the scene source.</param>
    /// <returns>A task completed with the new instance, or faulted with the load/instantiation error; the decoded
    /// scene document is released after instantiation.</returns>
    /// <exception cref="InvalidOperationException">The main loop is not running, so its context is unavailable.</exception>
    /// <remarks>Can be awaited from any thread while the main loop runs. The instantiation callback and its
    /// exceptions are marshalled through <see cref="Application.MainThreadContext"/>.</remarks>
    public static async Task<SceneInstance> LoadAsync(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        RequireMainThreadContext();

        Scene scene = await Assets.LoadAsync<Scene>(sourcePath);
        return await LoadAndInstantiateAsync(scene);
    }

    /// <summary>Loads the scene with the given identity without blocking and instantiates it on the main loop thread.</summary>
    /// <param name="guid">Identity of the scene asset.</param>
    /// <returns>A task completed with the new instance, or faulted with the load/instantiation error; the decoded
    /// scene document is released after instantiation.</returns>
    /// <exception cref="InvalidOperationException">The main loop is not running, so its context is unavailable.</exception>
    public static async Task<SceneInstance> LoadAsync(AssetGuid guid)
    {
        if (!guid.IsValid)
            throw new ArgumentException("Asset guid must be valid.", nameof(guid));

        RequireMainThreadContext();

        Scene scene = await Assets.LoadAsync<Scene>(guid);
        return await LoadAndInstantiateAsync(scene);
    }

    /// <summary>Destroys the instance's entities and releases its asset pins.</summary>
    /// <exception cref="InvalidOperationException">Called from a thread other than the main loop thread.</exception>
    public static void Unload(SceneInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        RequireMainThread(nameof(Unload));
        instance.Dispose();
    }

    /// <summary>Replaces <paramref name="current"/> with the scene at <paramref name="nextPath"/>.</summary>
    /// <param name="current">Instance to destroy after the new scene is instantiated; <c>null</c> to only load.</param>
    /// <param name="nextPath">Project-relative logical path of the scene to load.</param>
    /// <returns>The new instance.</returns>
    /// <remarks>When loading fails, <paramref name="current"/> is left untouched. Main thread only.</remarks>
    /// <exception cref="InvalidOperationException">Called from a thread other than the main loop thread.</exception>
    public static SceneInstance Switch(SceneInstance? current, string nextPath)
    {
        RequireMainThread(nameof(Switch));

        SceneInstance next = Load(nextPath);
        current?.Dispose();
        return next;
    }

    /// <summary>Creates the entities described by <paramref name="data"/>.</summary>
    /// <exception cref="InvalidOperationException">Called from a thread other than the main loop thread.</exception>
    /// <exception cref="InvalidDataException">Ids, parents, component names or referenced asset types are
    /// inconsistent.</exception>
    /// <exception cref="AssetLoadException">An eagerly referenced asset cannot be loaded.</exception>
    public static SceneInstance Instantiate(SceneData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        RequireMainThread(nameof(Instantiate));

        ComponentTypeRegistry.RegisterDefaults();

        List<EntityData> entities =
            data.Entities
            ?? throw new InvalidDataException("Scene data has no entity list.");

        Validate(data, entities);
        var created = new List<GameObject>(entities.Count);
        var byLocalId = new Dictionary<int, GameObject>(entities.Count);
        var pins = new Dictionary<AssetGuid, AssetHandle<IAsset>>();
        var context = new SerializationContext();
        var serializer = new ReflectionSerializer();

        try
        {
            CreateEntities(entities, created, byLocalId, context);
            ApplyHierarchy(entities, byLocalId);
            CreateComponents(entities, byLocalId, serializer, context, pins);
            ApplyAssetPins(created, pins);

            return new SceneInstance(created, byLocalId, pins);
        }
        catch
        {
            Rollback(created, pins);
            throw;
        }
    }

    private static SceneInstance LoadAndInstantiate(Scene scene)
    {
        try
        {
            return Instantiate(scene.Data);
        }
        finally
        {
            // The instance only needs the decoded document for the duration of instantiation.
            Assets.Unload(scene);
        }
    }

    private static async Task<SceneInstance> LoadAndInstantiateAsync(Scene scene)
    {
        try
        {
            return await InstantiateOnMainThreadAsync(scene.Data);
        }
        finally
        {
            Assets.Unload(scene);
        }
    }

    private static Task<SceneInstance> InstantiateOnMainThreadAsync(SceneData data)
    {
        MainThreadSynchronizationContext context = RequireMainThreadContext();

        var completion = new TaskCompletionSource<SceneInstance>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        context.Post(
            _ =>
            {
                try
                {
                    completion.TrySetResult(Instantiate(data));
                }
                catch (Exception error)
                {
                    completion.TrySetException(error);
                }
            },
            null
        );

        return completion.Task;
    }

    private static MainThreadSynchronizationContext RequireMainThreadContext()
    {
        if (
            Application.MainThreadContext is not MainThreadSynchronizationContext context
            || context.IsClosed
            || Application.MainThreadId == 0
        )
        {
            throw new InvalidOperationException(
                "SceneManager.LoadAsync needs the running main loop; its main-thread context is unavailable."
            );
        }

        return context;
    }

    private static void RequireMainThread(string operation)
    {
        if (!Application.IsMainThread)
        {
            throw new InvalidOperationException(
                $"SceneManager.{operation} must run on the main loop thread."
            );
        }
    }

    private static void Validate(SceneData data, List<EntityData> entities)
    {
        if (data.SchemaVersion != SceneData.CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported scene schemaVersion {data.SchemaVersion} "
                    + $"(expected {SceneData.CurrentSchemaVersion})."
            );
        }

        var declared = new Dictionary<int, EntityData>(entities.Count);
        foreach (EntityData entity in entities)
        {
            if (entity.Components is null)
            {
                throw new InvalidDataException(
                    $"Entity {entity.LocalId} has no component map."
                );
            }

            if (entity.LocalId < 0 || entity.LocalId >= data.NextLocalId)
            {
                throw new InvalidDataException(
                    $"Entity id {entity.LocalId} is outside [0, {data.NextLocalId})."
                );
            }

            if (!declared.TryAdd(entity.LocalId, entity))
            {
                throw new InvalidDataException(
                    $"Entity id {entity.LocalId} is declared more than once."
                );
            }
        }

        foreach (EntityData entity in entities)
        {
            if (entity.Parent == -1)
                continue;

            if (!declared.ContainsKey(entity.Parent))
            {
                throw new InvalidDataException(
                    $"Entity {entity.LocalId} references missing parent {entity.Parent}."
                );
            }

            // Walk to the root; a repeated id means the parent chain loops.
            var visited = new HashSet<int>();
            for (int current = entity.LocalId; current != -1; )
            {
                if (!visited.Add(current))
                {
                    throw new InvalidDataException(
                        $"Entity {entity.LocalId} has a cyclic parent chain."
                    );
                }

                current = declared[current].Parent;
            }
        }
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

    /// <summary>Creates every component of the scene, then applies its document fields.</summary>
    /// <remarks>
    /// <para>Creation is one pass over all entities, so a field can reference any component created by this scene
    /// regardless of entity or component order. Fields are applied in a second pass.</para>
    /// <para>Limitation: <c>Awake</c>/<c>OnEnable</c> run when the component is attached, before any field is
    /// applied. Those hooks therefore observe default field values; initialisation that depends on serialized
    /// state must use <c>Start</c> or later.</para>
    /// </remarks>
    private static void CreateComponents(
        List<EntityData> entities,
        Dictionary<int, GameObject> byLocalId,
        ReflectionSerializer serializer,
        SerializationContext context,
        Dictionary<AssetGuid, AssetHandle<IAsset>> pins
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

    private static void ApplyAssetPins(
        List<GameObject> created,
        Dictionary<AssetGuid, AssetHandle<IAsset>> pins
    )
    {
        foreach (GameObject gameObject in created)
        {
            foreach (Component component in EnumerateComponents(gameObject))
            {
                foreach (FieldInfo field in AssetRefFields(component.GetType()))
                {
                    if (
                        field.GetValue(component) is not IAssetRef assetRef
                        || !assetRef.AssetId.IsValid
                    )
                        continue;

                    Type? expected = AssetRefAssetType(field.FieldType);

                    if (pins.TryGetValue(assetRef.AssetId, out AssetHandle<IAsset>? existing))
                    {
                        EnsurePinType(existing, expected, component, field);
                        continue;
                    }

                    AssetHandle<IAsset> pin = AssetSystemHost.LoadHandle(assetRef.AssetId);
                    try
                    {
                        EnsurePinType(pin, expected, component, field);
                    }
                    catch
                    {
                        pin.Dispose();
                        throw;
                    }

                    pins.Add(assetRef.AssetId, pin);
                }
            }
        }
    }

    // AssetRef<T> declares the asset type its field expects; other IAssetRef shapes carry no type to check.
    private static Type? AssetRefAssetType(Type fieldType)
    {
        if (
            fieldType.IsGenericType
            && fieldType.GetGenericTypeDefinition() == typeof(AssetRef<>)
        )
            return fieldType.GetGenericArguments()[0];

        return null;
    }

    private static void EnsurePinType(
        AssetHandle<IAsset> pin,
        Type? expected,
        Component component,
        FieldInfo field
    )
    {
        if (expected is null || expected.IsInstanceOfType(pin.Asset))
            return;

        throw new InvalidDataException(
            $"Asset {pin.Guid.Value} referenced by {component.GetType().Name}.{field.Name} "
                + $"must be a '{expected.Name}'."
        );
    }

    private static void Rollback(
        List<GameObject> created,
        Dictionary<AssetGuid, AssetHandle<IAsset>> pins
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

    private static IEnumerable<Component> EnumerateComponents(GameObject gameObject)
    {
        yield return gameObject.Transform;

        IReadOnlyList<Component> components = gameObject.Components;
        for (int i = 0; i < components.Count; i++)
            yield return components[i];
    }

    private static FieldInfo[] AssetRefFields(Type type) =>
        s_assetRefFields.GetOrAdd(
            type,
            static componentType =>
                componentType
                    .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .Where(static field =>
                        typeof(IAssetRef).IsAssignableFrom(field.FieldType)
                    )
                    .ToArray()
        );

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
