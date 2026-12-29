using SilkEngine.Asset;

namespace SilkEngine.Rendering.Assets;

/// <summary>Bindings currently available to the render side; the pipeline resolves handles or scene asset identities.</summary>
/// <remarks>Handles are issued on the render thread. The added/removed queues are safe to consume from another
/// thread so the scene can follow binding lifetimes.</remarks>
public interface IRenderResourceTable
{
    /// <summary>Gets the binding behind a live handle.</summary>
    /// <typeparam name="T">Binding type to retrieve.</typeparam>
    /// <param name="handle">Handle previously published through <see cref="TryTakeAdded"/>.</param>
    /// <param name="binding">The binding when the handle is live and has the requested type.</param>
    /// <returns><c>false</c> when the handle is stale or holds another binding type.</returns>
    bool TryGetBinding<T>(RenderHandle handle, out T binding)
        where T : class, IRuntimeBinding;

    /// <summary>Gets the live binding for the asset handle carried by a scene snapshot.</summary>
    /// <param name="assetHandle">Asset handle from a <see cref="MeshFrameRecord"/>.</param>
    /// <param name="binding">The binding when the asset is bound with the requested type.</param>
    /// <returns><c>false</c> when the asset has no live binding of that type.</returns>
    /// <remarks>Render thread only.</remarks>
    bool TryGetBinding<T>(AssetHandle assetHandle, out T binding)
        where T : class, IRuntimeBinding;

    /// <summary>True while the handle refers to a live binding; safe to call from any thread.</summary>
    bool IsValid(RenderHandle handle);

    /// <summary>Number of handles currently bound.</summary>
    int BoundCount { get; }

    /// <summary>Number of assets waiting for an upload attempt.</summary>
    int PendingCount { get; }

    /// <summary>Number of assets whose last upload attempt failed.</summary>
    int FailedCount { get; }

    /// <summary>Takes one newly bound handle; thread-safe.</summary>
    bool TryTakeAdded(out RenderHandle handle);

    /// <summary>Takes one retired handle; thread-safe.</summary>
    bool TryTakeRemoved(out RenderHandle handle);

    /// <summary>Appends every live binding of the requested type to a reusable list.</summary>
    /// <param name="destination">List that receives the bindings; it is not cleared.</param>
    /// <returns>Number of appended bindings.</returns>
    /// <remarks>Render thread only.</remarks>
    int CollectBindings<T>(List<T> destination)
        where T : class, IRuntimeBinding;

    /// <summary>Adopts ready assets and uploads pending bindings within the frame budget.</summary>
    /// <param name="device">Device the bindings belong to.</param>
    void Drain(IRenderDevice device) { }

    /// <summary>Releases every binding owned by this table for <paramref name="device"/>.</summary>
    /// <param name="device">Device the bindings belong to.</param>
    void Dispose(IRenderDevice device) { }
}
