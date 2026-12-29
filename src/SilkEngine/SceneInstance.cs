using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;

namespace SilkEngine;

/// <summary>A loaded scene: the entities it created and the assets it keeps pinned.</summary>
/// <remarks>
/// <para>Created by <see cref="Scene"/> on the main thread. Unloading destroys every entity the scene created
/// (including copies made from scene-declared prefabs) and releases the scene's asset pins.</para>
/// <para><see cref="IsActive"/> only controls whether the scene contributes to the frame snapshot; it does not
/// change entity active states or component dispatch.</para>
/// </remarks>
public sealed class SceneInstance
{
    private readonly List<GameObject> _entities;
    private readonly Dictionary<AssetHandle, AssetHandle<IAsset>> _pins;
    private int _isActive = 1;
    private int _disposed;

    internal SceneInstance(
        List<GameObject> entities,
        Dictionary<AssetHandle, AssetHandle<IAsset>> pins
    )
    {
        _entities = entities;
        _pins = pins;
    }

    /// <summary>Entities created by this scene, including copies made from its declared prefabs.</summary>
    public IReadOnlyList<GameObject> Entities => _entities;

    /// <summary>Whether this scene contributes to the frame snapshot; set through <see cref="SetActive"/>.</summary>
    public bool IsActive => Volatile.Read(ref _isActive) != 0;

    /// <summary>Activates or deactivates this scene and returns it for chained calls.</summary>
    /// <param name="active">Whether the scene should contribute to the frame snapshot.</param>
    /// <returns>This instance.</returns>
    /// <exception cref="ObjectDisposedException">The scene was already unloaded.</exception>
    /// <exception cref="InvalidOperationException">Called from a thread other than the main loop thread.</exception>
    public SceneInstance SetActive(bool active)
    {
        Scene.SetActive(this, active);
        return this;
    }

    /// <summary>Unloads this scene and returns it for chained calls.</summary>
    /// <returns>This instance, now unloaded.</returns>
    /// <remarks>Equivalent to <see cref="Scene.Unload"/>. After unloading, <see cref="Entities"/> is empty,
    /// <see cref="IsActive"/> is false, <see cref="SetActive"/> throws <see cref="ObjectDisposedException"/>, and a
    /// second <see cref="Unload"/> is a no-op.</remarks>
    /// <exception cref="InvalidOperationException">Called from a thread other than the main loop thread.</exception>
    public SceneInstance Unload()
    {
        Scene.Unload(this);
        return this;
    }

    internal bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    internal void SetActiveState(bool active) => Volatile.Write(ref _isActive, active ? 1 : 0);

    /// <summary>Destroys the created entities and releases every asset pin; a second call does nothing.</summary>
    internal void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        Volatile.Write(ref _isActive, 0);
        Scene.ForgetInstance(this);

        for (int i = _entities.Count - 1; i >= 0; i--)
        {
            GameObject entity = _entities[i];

            // An entity destroyed by game code is gone from the store; a recycled id must not hit a new object.
            if (ReferenceEquals(GameObject.Find(entity.Id), entity))
            {
                GameObject.DestroyImmediate(entity);
            }
        }

        _entities.Clear();

        foreach (AssetHandle<IAsset> pin in _pins.Values)
        {
            pin.Dispose();
        }

        _pins.Clear();
    }
}
