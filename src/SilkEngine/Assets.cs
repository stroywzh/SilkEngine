using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.Internal;

namespace SilkEngine;

/// <summary>Business asset API: load by project-relative path or persistent identity.</summary>
/// <remarks>
/// Three ownership semantics are available:
/// <br/> <see cref="Load{T}(string)"/> shares a cached asset and never requires the caller to release it;
/// <br/> <see cref="LoadHandle{T}(string)"/> adds one caller ticket that the caller releases by disposing the handle;
/// <br/> <see cref="Unload(AssetHandle)"/> releases the engine's cache retention, which keeps the asset cached while it
/// is referenced but removes it once nothing else holds it. There is no hot reload or revision tracking.
/// </remarks>
public static class Assets
{
    /// <summary>Loads an asset by project-relative path; the engine keeps it cached.</summary>
    /// <exception cref="InvalidOperationException">The pipeline is not running/initialized, or the caller is the
    /// render thread.</exception>
    /// <exception cref="AssetLoadException">The asset table is unavailable or has no entry for the path.</exception>
    public static T Load<T>(string sourcePath)
        where T : IAsset => AssetSystemHost.Load<T>(sourcePath);

    /// <summary>Loads an asset by runtime handle; the engine keeps it cached.</summary>
    /// <exception cref="AssetLoadException">The asset table is unavailable or has no entry for the identity.</exception>
    public static T Load<T>(AssetHandle handle)
        where T : IAsset => AssetSystemHost.Load<T>(handle);

    /// <summary>Queues an asynchronous load by project-relative path.</summary>
    /// <returns>Task completed with the cached asset, or faulted/cancelled with the failure.</returns>
    public static Task<T> LoadAsync<T>(
        string sourcePath,
        CancellationToken cancellationToken = default
    )
        where T : IAsset => AssetSystemHost.LoadAsync<T>(sourcePath, cancellationToken);

    /// <summary>Queues an asynchronous load by runtime handle.</summary>
    /// <returns>Task completed with the cached asset, or faulted/cancelled with the failure.</returns>
    public static Task<T> LoadAsync<T>(
        AssetHandle handle,
        CancellationToken cancellationToken = default
    )
        where T : IAsset => AssetSystemHost.LoadAsync<T>(handle, cancellationToken);

    /// <summary>Loads an asset and returns a caller ticket that must be disposed to release it.</summary>
    public static AssetHandle<T> LoadHandle<T>(string sourcePath)
        where T : IAsset => AssetSystemHost.LoadHandle<T>(sourcePath);

    /// <summary>Loads an asset by handle and returns a caller ticket that must be disposed to release it.</summary>
    public static AssetHandle<T> LoadHandle<T>(AssetHandle handle)
        where T : IAsset => AssetSystemHost.LoadHandle<T>(handle);

    /// <summary>Queues an asynchronous load and returns a caller ticket for the asset.</summary>
    public static Task<AssetHandle<T>> LoadHandleAsync<T>(
        string sourcePath,
        CancellationToken cancellationToken
    )
        where T : IAsset => AssetSystemHost.LoadHandleAsync<T>(sourcePath, cancellationToken);

    /// <summary>Queues an asynchronous load by handle and returns a caller ticket for the asset.</summary>
    public static Task<AssetHandle<T>> LoadHandleAsync<T>(
        AssetHandle handle,
        CancellationToken cancellationToken
    )
        where T : IAsset => AssetSystemHost.LoadHandleAsync<T>(handle, cancellationToken);

    /// <summary>Releases the engine's cache retention for <paramref name="asset"/>; caller tickets still keep it alive.</summary>
    /// <returns><c>true</c> when the retention was released; <c>false</c> when it was already released or the
    /// asset is unknown.</returns>
    public static bool Unload(IAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return AssetSystemHost.Unload(asset.AssetHandle);
    }

    /// <summary>Releases the engine's cache retention for <paramref name="handle"/>; caller tickets still keep it alive.</summary>
    /// <returns><c>true</c> when the retention was released; <c>false</c> when it was already released or the
    /// identity is unknown.</returns>
    public static bool Unload(AssetHandle handle) => AssetSystemHost.Unload(handle);
}
