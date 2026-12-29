using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Runtime;
using SilkEngine.Scenes;

namespace SilkEngine;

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
public static class Scene
{
    /// <summary>Loaded scenes, in load order; main-thread only.</summary>
    /// <remarks>Every scene instance returned by <see cref="Load(string)"/>, <see cref="LoadAsync(string)"/>,
    /// <see cref="Instantiate(SceneData)"/> or <see cref="Switch"/> is listed until it is unloaded. Detached prefab
    /// instances are not scenes and are not listed here.</remarks>
    public static IReadOnlyList<SceneInstance> LoadedInstances => SceneRegistry.Loaded;

    /// <summary>Active scenes in load order; this is the source of the frame snapshot; main-thread only.</summary>
    /// <remarks>An instance is active while its <see cref="SceneInstance.IsActive"/> is true. The entities of active
    /// scenes, including copies of scene-declared prefabs, contribute cameras and draws to the frame snapshot.</remarks>
    public static IReadOnlyList<SceneInstance> ActiveInstances => SceneRegistry.Active;

    /// <summary>Loads and activates the scene at <paramref name="sourcePath"/> without changing other loaded
    /// instances.</summary>
    /// <param name="sourcePath">Project-relative logical path of the scene source, for example
    /// <c>Assets/Scenes/Test.scene</c>.</param>
    /// <exception cref="InvalidOperationException">Called from a thread other than the main loop thread.</exception>
    /// <exception cref="AssetLoadException">The table has no entry for the path or the artifact is unreadable.</exception>
    /// <exception cref="InvalidDataException">The scene document is inconsistent.</exception>
    /// <remarks>Loading never disturbs other loaded instances. Use <see cref="Switch"/> to replace an existing scene,
    /// <see cref="SetActive"/> to toggle snapshot contribution and <see cref="Unload"/> to unload a single
    /// instance.</remarks>
    public static SceneInstance Load(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        RequireMainThread(nameof(Load));
        return LoadAndInstantiate(Assets.Load<SceneAsset>(sourcePath));
    }

    /// <summary>Loads and instantiates the scene with the given identity.</summary>
    /// <exception cref="InvalidOperationException">Called from a thread other than the main loop thread.</exception>
    /// <exception cref="AssetLoadException">The table has no entry for the identity or the artifact is unreadable.</exception>
    /// <exception cref="InvalidDataException">The scene document is inconsistent.</exception>
    public static SceneInstance Load(AssetHandle handle)
    {
        if (handle is null || !handle.IsValid)
            throw new ArgumentException("Asset handle must be valid.", nameof(handle));

        RequireMainThread(nameof(Load));
        return LoadAndInstantiate(Assets.Load<SceneAsset>(handle));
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

        SceneAsset scene = await Assets.LoadAsync<SceneAsset>(sourcePath);
        return await LoadAndInstantiateAsync(scene);
    }

    /// <summary>Loads the scene with the given identity without blocking and instantiates it on the main loop thread.</summary>
    /// <param name="handle">Handle of the scene asset.</param>
    /// <returns>A task completed with the new instance, or faulted with the load/instantiation error; the decoded
    /// scene document is released after instantiation.</returns>
    /// <exception cref="InvalidOperationException">The main loop is not running, so its context is unavailable.</exception>
    public static async Task<SceneInstance> LoadAsync(AssetHandle handle)
    {
        if (handle is null || !handle.IsValid)
            throw new ArgumentException("Asset handle must be valid.", nameof(handle));

        RequireMainThreadContext();

        SceneAsset scene = await Assets.LoadAsync<SceneAsset>(handle);
        return await LoadAndInstantiateAsync(scene);
    }

    /// <summary>Unloads a single scene: destroys its entities, including scene-declared prefab copies, and releases its
    /// asset pins; other loaded scenes are untouched.</summary>
    /// <exception cref="InvalidOperationException">Called from a thread other than the main loop thread.</exception>
    public static void Unload(SceneInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        RequireMainThread(nameof(Unload));
        instance.Dispose();
    }

    /// <summary>Toggles whether <paramref name="instance"/> contributes to the frame snapshot.</summary>
    /// <remarks>Main thread only. Active state never changes entity active flags, component dispatch or asset pins.</remarks>
    /// <exception cref="InvalidOperationException">Called from a thread other than the main loop thread.</exception>
    /// <exception cref="ObjectDisposedException">The instance was already disposed.</exception>
    public static void SetActive(SceneInstance instance, bool active)
    {
        ArgumentNullException.ThrowIfNull(instance);
        RequireMainThread(nameof(SetActive));

        if (instance.IsDisposed)
            throw new ObjectDisposedException(nameof(SceneInstance));

        instance.SetActiveState(active);
        SceneRegistry.SyncActive(instance, active);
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

    /// <summary>Creates the entities described by <paramref name="data"/>, including scene-declared prefab
    /// instances.</summary>
    /// <remarks>The new instance is loaded and active; other loaded instances keep their state.</remarks>
    /// <exception cref="InvalidOperationException">Called from a thread other than the main loop thread.</exception>
    /// <exception cref="InvalidDataException">Ids, parents, prefab placements, component names or referenced asset
    /// types are inconsistent.</exception>
    /// <exception cref="AssetLoadException">An eagerly referenced asset cannot be loaded.</exception>
    public static SceneInstance Instantiate(SceneData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        RequireMainThread(nameof(Instantiate));
        ComponentTypeRegistry.RegisterDefaults();

        return SceneInstantiator.Instantiate(data);
    }

    /// <summary>Creates a detached prefab instance and places its root node at <paramref name="position"/>.</summary>
    /// <param name="prefab">Decoded prefab object graph.</param>
    /// <param name="position">World position of the prefab root; the root's authored rotation and scale are kept.</param>
    /// <returns>The root GameObject of the copied prefab tree.</returns>
    /// <remarks>
    /// <para>A prefab is an asset; an instantiated prefab is an ordinary GameObject tree. A detached instance is not
    /// owned by a scene, so it does not contribute to the frame snapshot; only scene-owned prefab placements are
    /// rendered.</para>
    /// <para>The assets referenced by the prefab graph stay pinned until <see cref="UnloadPrefab"/> is called. The
    /// prefab asset itself is not kept loaded by this overload.</para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">Called from a thread other than the main loop thread.</exception>
    /// <exception cref="InvalidDataException">The prefab object graph is inconsistent.</exception>
    /// <exception cref="AssetLoadException">A referenced asset cannot be loaded.</exception>
    public static GameObject InstantiatePrefab(Prefab prefab, Vector3 position)
    {
        ArgumentNullException.ThrowIfNull(prefab);
        RequireMainThread(nameof(InstantiatePrefab));
        ComponentTypeRegistry.RegisterDefaults();

        return PrefabInstantiator.InstantiateDetached(prefab.Data, position);
    }

    /// <summary>Loads the prefab at <paramref name="sourcePath"/> and creates a detached instance with its root node
    /// at <paramref name="position"/>; the decoded prefab document is released after instantiation.</summary>
    /// <exception cref="InvalidOperationException">Called from a thread other than the main loop thread.</exception>
    /// <exception cref="AssetLoadException">The table has no entry for the path or the artifact is unreadable.</exception>
    /// <exception cref="InvalidDataException">The prefab object graph is inconsistent.</exception>
    public static GameObject InstantiatePrefab(string sourcePath, Vector3 position)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        RequireMainThread(nameof(InstantiatePrefab));
        ComponentTypeRegistry.RegisterDefaults();

        Prefab prefab = Assets.Load<Prefab>(sourcePath);
        try
        {
            return PrefabInstantiator.InstantiateDetached(prefab.Data, position);
        }
        finally
        {
            Assets.Unload(prefab);
        }
    }

    /// <summary>Loads the prefab with the given identity and creates a detached instance with its root node at
    /// <paramref name="position"/>; the decoded prefab document is released after instantiation.</summary>
    /// <exception cref="InvalidOperationException">Called from a thread other than the main loop thread.</exception>
    /// <exception cref="AssetLoadException">The table has no entry for the identity or the artifact is unreadable.</exception>
    /// <exception cref="InvalidDataException">The prefab object graph is inconsistent.</exception>
    public static GameObject InstantiatePrefab(AssetHandle handle, Vector3 position)
    {
        if (handle is null || !handle.IsValid)
            throw new ArgumentException("Asset handle must be valid.", nameof(handle));

        RequireMainThread(nameof(InstantiatePrefab));
        ComponentTypeRegistry.RegisterDefaults();

        Prefab prefab = Assets.Load<Prefab>(handle);
        try
        {
            return PrefabInstantiator.InstantiateDetached(prefab.Data, position);
        }
        finally
        {
            Assets.Unload(prefab);
        }
    }

    /// <summary>Destroys a detached prefab instance and releases the assets its graph pins.</summary>
    /// <param name="root">Root GameObject returned by an <see cref="InstantiatePrefab(Prefab, Vector3)"/> overload.</param>
    /// <remarks>Main thread only. Scene-declared prefab copies are destroyed with their scene and are not accepted
    /// here.</remarks>
    /// <exception cref="InvalidOperationException">Called from a thread other than the main loop thread.</exception>
    /// <exception cref="ArgumentException"><paramref name="root"/> is not a detached prefab instance root.</exception>
    public static void UnloadPrefab(GameObject root)
    {
        ArgumentNullException.ThrowIfNull(root);
        RequireMainThread(nameof(UnloadPrefab));

        PrefabInstantiator.UnloadDetached(root);
    }

    internal static void ForgetInstance(SceneInstance instance) => SceneRegistry.Forget(instance);

    private static SceneInstance LoadAndInstantiate(SceneAsset scene)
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

    private static async Task<SceneInstance> LoadAndInstantiateAsync(SceneAsset scene)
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
                "Scene.LoadAsync needs the running main loop; its main-thread context is unavailable."
            );
        }

        return context;
    }

    private static void RequireMainThread(string operation)
    {
        if (!Application.IsMainThread)
        {
            throw new InvalidOperationException(
                $"Scene.{operation} must run on the main loop thread."
            );
        }
    }
}
