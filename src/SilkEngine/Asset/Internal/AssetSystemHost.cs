using System.Diagnostics.CodeAnalysis;
using System.IO;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Runtime;

namespace SilkEngine.Asset.Internal;

/// <summary>Internal composition root for the asset pipeline; the public facade forwards here.</summary>
/// <remarks>The engine main loop is the single owner of <see cref="AssetRecordStore"/>: it drains commands, registers
/// decoded drafts, publishes snapshots and processes releases. Deserialization itself runs on the thread pool.</remarks>
internal static class AssetSystemHost
{
    private const byte LoadNotAccepted = 0;
    private const byte LoadAccepted = 1;
    private static readonly ManualResetEventSlim Initialized = new(initialState: false);
    private static int _loadsAccepted;
    private static AssetPump? _pump;

    internal static AssetDispatcher Dispatcher { get; } = new();

    internal static AssetResolver Resolver { get; } = new();

    internal static AssetRecordStore Store { get; } = new();

    /// <summary>The main-loop pump currently driving owner-thread work.</summary>
    internal static AssetPump Pump =>
        Volatile.Read(ref _pump)
        ?? throw new InvalidOperationException("The asset pump is not running.");

    internal static void AttachPump(AssetPump pump) => Volatile.Write(ref _pump, pump);

    /// <summary>Marks the asset pipeline as initialized for waiters on the host thread.</summary>
    internal static void SignalInitialized() => Initialized.Set();

    /// <summary>Waits up to <paramref name="timeout"/> for the pipeline to signal initialization.</summary>
    internal static bool WaitInitialized(TimeSpan timeout) => Initialized.Wait(timeout);

    /// <summary>Loads and attaches the asset table from <paramref name="layout"/>; failures are logged.</summary>
    internal static void LoadCatalog(AssetLibraryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        try
        {
            AssetTableCatalog catalog = AssetTableCatalog.Open(layout);
            Resolver.AttachCatalog(catalog);
            Log.Info($"Asset table: {catalog.Count} asset(s) from '{layout.TablePath}'.");
        }
        catch (Exception error)
            when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Log.Warning($"Asset table unavailable ('{layout.TablePath}'): {error.Message}");
        }
    }

    internal static void Initialize()
    {
        Resolver.Initialize();
        RequestStart();

        string? libraryPath = Application.AssetSetting.LibraryPath;
        if (string.IsNullOrWhiteSpace(libraryPath))
        {
            Log.Warning("No asset library configured; asset loads will fail.");
        }
        else
        {
            LoadCatalog(AssetLibraryLayout.Create(libraryPath));
        }

        SignalInitialized();
    }

    private static void RequestStart() => Volatile.Write(ref _loadsAccepted, LoadAccepted);

    internal static void RequestStop() => Volatile.Write(ref _loadsAccepted, LoadNotAccepted);

    internal static void StopCore()
    {
        Store.ReleaseAllRetention();
        Store.Commit();

        // The next engine instance must attach its own owner thread instead of inheriting this one.
        Dispatcher.DetachOwner();

        Volatile.Write(ref _pump, null);
    }

    /// <summary>Loads an asset by project-relative logical path; the store retention keeps it alive until unloaded.</summary>
    internal static T Load<T>(string sourcePath)
        where T : IAsset
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        EnsureReady();

        return LoadRecord<T>(Resolver.ResolveRecord(sourcePath));
    }

    /// <summary>Loads an asset by persistent identity; the store retention keeps it alive until unloaded.</summary>
    internal static T Load<T>(AssetGuid guid)
        where T : IAsset
    {
        if (!guid.IsValid)
            throw new ArgumentException("Asset guid must be valid.", nameof(guid));

        EnsureReady();

        return LoadRecord<T>(Resolver.ResolveRecord(guid));
    }

    /// <summary>Loads an asset by its runtime handle; the store retention keeps it alive until unloaded.</summary>
    internal static T Load<T>(AssetHandle handle)
        where T : IAsset => Load<T>(RequireGuid(handle));

    /// <summary>Queues an asynchronous load by project-relative logical path.</summary>
    internal static Task<T> LoadAsync<T>(
        string sourcePath,
        CancellationToken cancellationToken = default
    )
        where T : IAsset
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        EnsureReady();

        return LoadRecordAsync<T>(Resolver.ResolveRecord(sourcePath), cancellationToken);
    }

    /// <summary>Queues an asynchronous load by persistent identity.</summary>
    internal static Task<T> LoadAsync<T>(
        AssetGuid guid,
        CancellationToken cancellationToken = default
    )
        where T : IAsset
    {
        if (!guid.IsValid)
            throw new ArgumentException("Asset guid must be valid.", nameof(guid));

        EnsureReady();

        return LoadRecordAsync<T>(Resolver.ResolveRecord(guid), cancellationToken);
    }

    /// <summary>Queues an asynchronous load by runtime handle.</summary>
    internal static Task<T> LoadAsync<T>(
        AssetHandle handle,
        CancellationToken cancellationToken = default
    )
        where T : IAsset => LoadAsync<T>(RequireGuid(handle), cancellationToken);

    private static T LoadRecord<T>(AssetTableRecord record)
        where T : IAsset
    {
        IAssetSerializer serializer = RequireSerializer<T>(record.Type);
        AssetLoadSource source = Resolver.ResolveSource(record);
        return LoadSyncCore<T>(source, serializer);
    }

    private static Task<T> LoadRecordAsync<T>(AssetTableRecord record, CancellationToken token)
        where T : IAsset
    {
        IAssetSerializer serializer = RequireSerializer<T>(record.Type);
        AssetLoadSource source = Resolver.ResolveSource(record);
        return LoadAsyncCore<T>(source, serializer, token);
    }

    // Synchronous load path; the returned asset is kept alive by the store retention.
    private static T LoadSyncCore<T>(
        AssetLoadSource source,
        IAssetSerializer serializer,
        CancellationToken token = default
    )
        where T : IAsset
    {
        if (ThreadRegistry.IsRenderThread)
        {
            throw new InvalidOperationException(
                "Assets.Load<T> must not run on the render thread; use LoadAsync<T> or the render bridge."
            );
        }

        var request = new AssetLoadRequest(
            source,
            serializer,
            (token != default) ? token : CancellationToken.None,
            blocking: true
        );

        if (Dispatcher.IsOwnerThread)
        {
            // Route an owner-thread blocking load through the same pump so it joins an in-flight deserialize for
            // the same asset instead of decoding the payload a second time. The owner must drive the pump
            // itself while it blocks; the main loop is not available for that.
            AssetPump pump = Pump;
            if (pump.IsPumping || pump.IsStopped)
            {
                if (Store.TryReuse(source.Guid, out IAsset? cached))
                    return Cast<T>(cached!);

                AssetDraft draft = serializer.Deserialize(source);
                IAsset registered = Store.Register(source.Guid, draft, out _);
                Store.Commit();
                return Cast<T>(registered);
            }

            SubmitLoad(request);

            int spinsCounter = 0;
            while (!request.Completion.Task.IsCompleted)
            {
                if (pump.IsStopped)
                    break;

                pump.Pump();
                spinsCounter++;

                if (spinsCounter <= 10)
                {
                    continue;
                }
                else if (spinsCounter <= 64)
                {
                    Thread.Yield();
                }
                else
                {
                    Thread.Sleep(1);
                }

                // // SpinWait 和 轮询中if下ThreadSleep 到时候再说吧
                // SpinWait.SpinUntil(() =>
                // {
                //     return request.Completion.Task.IsCompleted;
                // });

                // if (!request.Completion.Task.IsCompleted)
                // {
                //     Thread.Sleep(1);
                // }
            }

            if (!request.Completion.Task.IsCompletedSuccessfully)
            {
                throw new AssetLoadException("Unable to complete the Task.");
            }

            return Cast<T>(request.Completion.Task.GetAwaiter().GetResult());
        }

        SubmitLoad(request);
        IAsset asset = request.Completion.Task.GetAwaiter().GetResult();
        return Cast<T>(asset);
    }

    private static Task<T> LoadAsyncCore<T>(
        AssetLoadSource source,
        IAssetSerializer serializer,
        CancellationToken cancellationToken
    )
        where T : IAsset
    {
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled<T>(cancellationToken);

        var request = new AssetLoadRequest(source, serializer, cancellationToken, blocking: false);
        SubmitLoad(request);

        return AwaitAs<T>(request.Completion.Task);
    }

    // Admission is atomic: the caller is rejected before the command is queued, so the queue and the
    // in-flight decode budget share one bound.
    private static void SubmitLoad(AssetLoadRequest request)
    {
        int maxPending = Application.AssetSetting.MaxPendingRequests;
        if (!Dispatcher.TrySubmitLoad(AssetCommand.Load(request), maxPending))
        {
            throw new InvalidOperationException(
                $"The asset pipeline already has {maxPending} pending request(s) (queue + in-flight); retry after the current batch completes."
            );
        }
    }

    internal static bool TryGet<T>(AssetGuid guid, out T asset)
        where T : IAsset
    {
        if (Store.TryGet(guid, out AssetView view) && view.Asset is T typed)
        {
            asset = typed;
            return true;
        }

        asset = default!;
        return false;
    }

    /// <summary>Reads the currently published asset named by a runtime handle.</summary>
    internal static bool TryGet<T>(AssetHandle handle, out T asset)
        where T : IAsset
    {
        if (handle is not null && Store.TryGet(handle.Id, out AssetView view) && view.Asset is T typed)
        {
            asset = typed;
            return true;
        }

        asset = default!;
        return false;
    }

    /// <summary>Releases the store retention for one asset; scene loading releases the scene document after
    /// instantiation.</summary>
    internal static bool Unload(AssetGuid guid)
    {
        if (!guid.IsValid)
            return false;

        if (Dispatcher.IsOwnerThread)
        {
            bool unloaded = Store.Unload(
                guid,
                Environment.TickCount64,
                defer: true,
                Application.AssetSetting.DeferredReleaseWindow
            );

            Store.Commit();
            return unloaded;
        }

        // Do not report success for a record that is not ready to unload (for example while its
        // decode is still in flight); otherwise the queued command cannot release anything.
        if (!Store.TryGet(guid, out AssetView view) || !view.Lifetime.RetentionCount)
            return false;

        Dispatcher.Submit(AssetCommand.Unload(guid));
        return true;
    }

    /// <summary>Releases the store retention for the asset named by a runtime handle.</summary>
    internal static bool Unload(AssetHandle handle)
    {
        if (handle is null || !handle.Id.IsValid)
            return false;

        return Unload(handle.Id);
    }

    /// <summary>Loads an asset by path and returns a caller ticket for it.</summary>
    internal static AssetHandle<T> LoadHandle<T>(string sourcePath)
        where T : IAsset
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        EnsureReady();

        return AcquireTicket<T>(LoadRecord<T>(Resolver.ResolveRecord(sourcePath)));
    }

    /// <summary>Loads an asset by identity and returns a caller ticket for it.</summary>
    internal static AssetHandle<T> LoadHandle<T>(AssetGuid guid)
        where T : IAsset
    {
        if (!guid.IsValid)
            throw new ArgumentException("Asset guid must be valid.", nameof(guid));

        EnsureReady();

        return AcquireTicket<T>(LoadRecord<T>(Resolver.ResolveRecord(guid)));
    }

    /// <summary>Loads an asset by runtime handle and returns a caller ticket for it.</summary>
    internal static AssetHandle<T> LoadHandle<T>(AssetHandle handle)
        where T : IAsset => LoadHandle<T>(RequireGuid(handle));

    /// <summary>Loads an asset by identity and returns a caller ticket without a caller-type check.</summary>
    /// <remarks>Used by scene loading, which resolves the CLR type from the table record instead of a generic
    /// parameter.</remarks>
    internal static AssetHandle<IAsset> LoadHandle(AssetGuid guid)
    {
        if (!guid.IsValid)
            throw new ArgumentException("Asset guid must be valid.", nameof(guid));

        EnsureReady();

        AssetTableRecord record = Resolver.ResolveRecord(guid);
        IAssetSerializer serializer = Resolver.ResolveSerializer(record.Type);
        AssetLoadSource source = Resolver.ResolveSource(record);
        return AcquireTicket<IAsset>(LoadSyncCore<IAsset>(source, serializer));
    }

    /// <summary>Loads an asset by runtime handle and returns a caller ticket without a caller-type check.</summary>
    internal static AssetHandle<IAsset> LoadHandle(AssetHandle handle) =>
        LoadHandle(RequireGuid(handle));

    /// <summary>Queues an async load by path and returns a caller ticket for the asset.</summary>
    internal static async Task<AssetHandle<T>> LoadHandleAsync<T>(
        string sourcePath,
        CancellationToken cancellationToken
    )
        where T : IAsset
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        EnsureReady();

        T asset = await LoadRecordAsync<T>(Resolver.ResolveRecord(sourcePath), cancellationToken)
            .ConfigureAwait(false);
        return AcquireTicket<T>(asset);
    }

    /// <summary>Queues an async load by identity and returns a caller ticket for the asset.</summary>
    internal static async Task<AssetHandle<T>> LoadHandleAsync<T>(
        AssetGuid guid,
        CancellationToken cancellationToken
    )
        where T : IAsset
    {
        if (!guid.IsValid)
            throw new ArgumentException("Asset guid must be valid.", nameof(guid));

        EnsureReady();

        T asset = await LoadRecordAsync<T>(Resolver.ResolveRecord(guid), cancellationToken)
            .ConfigureAwait(false);
        return AcquireTicket<T>(asset);
    }

    /// <summary>Queues an async load by runtime handle and returns a caller ticket for the asset.</summary>
    internal static async Task<AssetHandle<T>> LoadHandleAsync<T>(
        AssetHandle handle,
        CancellationToken cancellationToken
    )
        where T : IAsset
    {
        AssetGuid id = RequireGuid(handle);
        T asset = await LoadRecordAsync<T>(Resolver.ResolveRecord(id), cancellationToken)
            .ConfigureAwait(false);
        return AcquireTicket<T>(asset);
    }

    // Takes a caller ticket on a freshly loaded asset; the store retention stays independent. The asset carries the
    // lifetime of its record, so the ticket only needs to bump the record's ticket count.
    private static AssetHandle<T> AcquireTicket<T>(T asset)
        where T : IAsset
    {
        if (asset is not AssetBase assetBase)
            throw new InvalidOperationException("Asset factory must return AssetBase.");

        if (!assetBase.Lifetime.AddTicketCount())
            throw new InvalidOperationException($"Asset {assetBase.Guid} is no longer alive.");

        return new AssetHandle<T>(assetBase.Guid, asset, assetBase.Lifetime);
    }

    /// <summary>Takes one render pin on a retained asset; returns null when the record or its retention is gone.</summary>
    internal static AssetHandle<T>? TryAcquireRenderPin<T>(AssetGuid guid)
        where T : IAsset
    {
        if (!Store.TryGet(guid, out AssetView view) || view.Asset is not T typed)
            return null;

        if (!view.Lifetime.TryAddRenderTicket())
            return null;

        return new AssetHandle<T>(guid, typed, view.Lifetime);
    }

    /// <summary>Takes one caller ticket for an existing handle; throws when the record is gone.</summary>
    internal static void AcquireHandleRef(AssetGuid guid, AssetLifetime lifetime)
    {
        ArgumentNullException.ThrowIfNull(lifetime);

        if (!lifetime.AddTicketCount())
            throw new InvalidOperationException($"Asset {guid} is no longer alive.");
    }

    /// <summary>Releases one caller ticket held by a handle; safe to call from any thread.</summary>
    internal static void ReleaseHandle(AssetGuid guid, AssetLifetime lifetime)
    {
        ArgumentNullException.ThrowIfNull(lifetime);

        lifetime.ReleaseTicket();
    }

    /// <summary>Releases the retention carried by a store handle; internal unload and shutdown only.</summary>
    internal static void ReleaseRetention(AssetGuid guid, AssetLifetime lifetime)
    {
        ArgumentNullException.ThrowIfNull(lifetime);

        lifetime.ReleaseRetention();
    }

    private static void EnsureReady()
    {
        if (!Dispatcher.HasOwner)
        {
            throw new InvalidOperationException(
                "The asset pipeline is not running; start the engine before loading assets."
            );
        }

        if (!Resolver.IsInitialized)
        {
            throw new InvalidOperationException(
                "The asset pipeline is not initialized; the asset table must be loaded before loading assets."
            );
        }

        if (Volatile.Read(ref _loadsAccepted) == 0)
        {
            throw new InvalidOperationException(
                "The asset pipeline is stopping; new load requests are not accepted."
            );
        }
    }

    private static AssetGuid RequireGuid(AssetHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);

        if (!handle.IsValid || !handle.Id.IsValid)
            throw new ArgumentException("Asset handle must be valid.", nameof(handle));

        return handle.Id;
    }

    private static IAssetSerializer RequireSerializer<T>(AssetTypeId type)
        where T : IAsset
    {
        IAssetSerializer serializer = Resolver.ResolveSerializer(type);
        if (serializer.AssetClrType != typeof(T))
        {
            throw new AssetLoadException(
                AssetLoadFailure.TypeMismatch,
                $"Asset type '{serializer.AssetClrType.Name}' was requested as '{typeof(T).Name}'."
            );
        }

        return serializer;
    }

    private static async Task<T> AwaitAs<T>(Task<IAsset> task)
        where T : IAsset
    {
        IAsset asset = await task.ConfigureAwait(false);
        return Cast<T>(asset);
    }

    private static T Cast<T>(IAsset asset)
        where T : IAsset
    {
        if (asset is T typed)
            return typed;

        throw new InvalidOperationException(
            $"Asset serializer for '{typeof(T).FullName}' returned '{asset.GetType().FullName}'."
        );
    }
}
