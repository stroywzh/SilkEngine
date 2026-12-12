using System.Runtime.ExceptionServices;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;

namespace SilkEngine.Core.AssetSystem.Runtime;

internal enum AssetCommandKind : byte
{
    Load = 0,
    Unload = 1,
}

/// <summary>One queued owner-thread command: a load or a retention release.</summary>
internal readonly struct AssetCommand
{
    private AssetCommand(AssetCommandKind kind, AssetLoadRequest? request, AssetGuid guid)
    {
        Kind = kind;
        Request = request;
        Guid = guid;
    }

    internal AssetCommandKind Kind { get; }

    internal AssetLoadRequest? Request { get; }

    internal AssetGuid Guid { get; }

    internal static AssetCommand Load(AssetLoadRequest request) =>
        new(AssetCommandKind.Load, request, AssetGuid.Invalid);

    internal static AssetCommand Unload(AssetGuid guid) =>
        new(AssetCommandKind.Unload, null, guid);
}

/// <summary>One asynchronous or blocking load request; completion handling depends on <see cref="Blocking"/>.</summary>
internal sealed class AssetLoadRequest
{
    private int _abandoned;
    private int _admitted;

    internal AssetLoadRequest(
        AssetLoadSource source,
        IAssetSerializer serializer,
        CancellationToken cancellationToken,
        bool blocking
    )
    {
        Source = source;
        Serializer = serializer;
        CancellationToken = cancellationToken;
        Blocking = blocking;
        Completion = new TaskCompletionSource<IAsset>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
    }

    internal AssetLoadSource Source { get; }

    /// <summary>Identity of the requested asset; requests for the same identity share one deserialize.</summary>
    internal AssetGuid Guid => Source.Guid;

    /// <summary>Project-relative logical path, used for diagnostics only.</summary>
    internal string ProjectPath => Source.ProjectPath;

    internal IAssetSerializer Serializer { get; }

    internal CancellationToken CancellationToken { get; }

    /// <summary>True when the caller blocks; the owner thread then completes the task directly.</summary>
    internal bool Blocking { get; }

    /// <summary>Set by shutdown for requests that must not be registered any more.</summary>
    internal bool Abandoned
    {
        get => Volatile.Read(ref _abandoned) != 0;
        set => Volatile.Write(ref _abandoned, value ? 1 : 0);
    }

    internal TaskCompletionSource<IAsset> Completion { get; }

    /// <summary>Marks this request as counted against the pending-request budget; the dispatcher calls this once.</summary>
    internal void Admit() => Volatile.Write(ref _admitted, 1);

    /// <summary>Releases the pending-request slot; false when it was already released.</summary>
    internal bool ReleaseAdmission() => Interlocked.Exchange(ref _admitted, 0) == 1;
}

/// <summary>Thread-pool deserialize result.</summary>
internal readonly struct DecodeResult
{
    internal DecodeResult(
        AssetLoadRequest request,
        AssetDraft? draft,
        Exception? error,
        bool canceled
    )
    {
        Request = request;
        Draft = draft;
        Error = error;
        Canceled = canceled;
    }

    internal AssetLoadRequest Request { get; }

    internal AssetDraft? Draft { get; }

    internal Exception? Error { get; }

    internal bool Canceled { get; }
}

/// <summary>Outcome handed to the main-loop pump for async callers.</summary>
internal readonly struct AssetCompletion
{
    private AssetCompletion(
        AssetLoadRequest request,
        IAsset? asset,
        ExceptionDispatchInfo? failure,
        bool canceled
    )
    {
        Request = request;
        Asset = asset;
        Failure = failure;
        IsCanceled = canceled;
    }

    internal AssetLoadRequest Request { get; }

    internal IAsset? Asset { get; }

    internal ExceptionDispatchInfo? Failure { get; }

    internal bool IsCanceled { get; }

    internal static AssetCompletion Loaded(AssetLoadRequest request, IAsset asset) =>
        new(request, asset, null, false);

    internal static AssetCompletion Failed(AssetLoadRequest request, Exception error) =>
        new(request, null, ExceptionDispatchInfo.Capture(error), false);

    internal static AssetCompletion Canceled(AssetLoadRequest request) =>
        new(request, null, null, true);
}
