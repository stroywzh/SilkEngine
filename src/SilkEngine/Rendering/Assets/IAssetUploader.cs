using System.Diagnostics.CodeAnalysis;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;


namespace SilkEngine.Rendering.Assets;

/// <summary>Result of one render-side asset upload attempt.</summary>
internal enum AssetUploadResult : byte
{
    /// <summary>The binding was created and the asset is ready to draw.</summary>
    Uploaded = 0,

    /// <summary>The asset data cannot be uploaded; the table records the failure and keeps the fallback.</summary>
    Failed = 1,

    /// <summary>The asset is not applicable to this backend; the table drops it without counting a failure.</summary>
    Skipped = 2,
}

/// <summary>One upload attempt's view of the asset record and the device.</summary>
/// <remarks>The payload is borrowed for the duration of the upload call only; uploaders must not retain or dispose
/// it. The payload lives with the asset record and is released when that record is removed.</remarks>
internal readonly struct AssetUploadContext
{
    private readonly AssetView _view;

    internal AssetUploadContext(AssetView view, IRenderDevice device)
    {
        _view = view;
        Device = device;
    }

    internal IRenderDevice Device { get; }

    internal bool TryGetAsset<T>([NotNullWhen(true)] out T asset)
        where T : class, IAsset
    {
        if (_view.Asset is T typed)
        {
            asset = typed;
            return true;
        }

        asset = default!;
        return false;
    }

    /// <summary>Borrows the decoded payload for this upload call; the uploader must not retain it.</summary>
    internal bool TryPeekPayload<T>(out T payload)
        where T : class, IAssetPayload => _view.Payload.TryBorrow<T>(out payload);
}

/// <summary>Turns one ready asset handle into a device binding; called on the render thread.</summary>
/// <remarks>Engine-internal: the context supplies the record and payload. Return
/// <see cref="AssetUploadResult.Failed"/> for unusable data; device contract failures must propagate.</remarks>
internal interface IAssetUploader
{
    /// <summary>Asset type this uploader handles; matched against the asset's exact CLR type.</summary>
    Type AssetType { get; }

    /// <summary>Upload attempts this uploader may run per render frame; 0 or less leaves only the table-wide budget.</summary>
    int UploadsPerFrame => 0;

    /// <summary>Uploads the asset's payload and returns the binding that owns the device resource.</summary>
    AssetUploadResult TryUpload(in AssetUploadContext context, out IRuntimeBinding binding);
}

/// <summary>Render-side effects an upload run applies to the owning binding table.</summary>
internal interface IAssetUploadHost
{
    /// <summary>Attempts to read the asset record for <paramref name="assetHandle"/>.</summary>
    internal bool TryGetView(AssetHandle assetHandle, out AssetView view);

    /// <summary>True when <paramref name="assetHandle"/> already has a live binding.</summary>
    bool IsBound(AssetHandle assetHandle);

    /// <summary>Releases the render pin for <paramref name="assetHandle"/>.</summary>
    void DropPin(AssetHandle assetHandle);

    /// <summary>Counts one pending id discarded because its asset or view was unavailable.</summary>
    void CountDropped();

    /// <summary>Installs an uploaded binding owned by the table.</summary>
    void AddUploadedBinding(AssetHandle assetHandle, IRuntimeBinding binding);

    /// <summary>Records one failed upload attempt and applies the table's fallback policy.</summary>
    internal void ReportUploadFailure(
        IRenderDevice device,
        AssetHandle assetHandle,
        IAsset asset,
        IAssetUploader uploader
    );
}
