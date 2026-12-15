using System.IO;
using System.Text;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.Payload;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Asset.Internal;

/// <summary>Shared serializer flow: decode, validate, create payload, then build the draft.</summary>
/// <remarks>Serializers are shared across decode threads; subclasses must not keep per-load state.</remarks>
internal abstract class AssetSerializerBase<TData, TAsset> : IAssetSerializer
    where TData : class
    where TAsset : IAsset
{
    public abstract AssetTypeId Type { get; }

    public Type AssetClrType => typeof(TAsset);

    public AssetDraft Deserialize(in AssetLoadSource source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source.ProjectPath);

        TData data = LoadData(in source);
        Validate(data, in source);
        IAssetPayload payload = CreatePayload(data, in source);

        return new AssetDraft(payload) { AssetFactory = handle => CreateAsset(handle, data) };
    }

    /// <summary>Decodes the asset data; the default reads the artifact JSON.</summary>
    protected virtual TData LoadData(in AssetLoadSource source) => DecodeArtifact<TData>(in source);

    /// <summary>Validates decoded data before payload allocation; the default accepts it.</summary>
    protected virtual void Validate(TData data, in AssetLoadSource source) { }

    /// <summary>Creates the runtime payload; the default is empty.</summary>
    protected virtual IAssetPayload CreatePayload(TData data, in AssetLoadSource source) =>
        new EmptyPayload();

    /// <summary>Creates the runtime asset bound to the store-issued handle.</summary>
    protected abstract TAsset CreateAsset(AssetHandle handle, TData data);

    /// <summary>Display name used in load-failure messages.</summary>
    protected virtual string AssetDisplayName => typeof(TAsset).Name;

    /// <summary>Describes the expected payload size when the artifact length differs.</summary>
    protected virtual string DescribePayloadSizeMismatch(
        TData data,
        int expectedBytes,
        long actualBytes
    ) => $"expected {expectedBytes} bytes.";

    /// <summary>Creates the failure for a missing artifact.</summary>
    protected virtual AssetLoadException ArtifactMissing(in AssetLoadSource source) =>
        new(
            AssetLoadFailure.ArtifactMissing,
            $"{AssetDisplayName} artifact missing for '{source.ProjectPath}'. Reimport the asset."
        );

    /// <summary>Creates the failure for an invalid artifact document.</summary>
    protected virtual AssetLoadException ArtifactInvalid(
        in AssetLoadSource source,
        Exception error
    ) =>
        new(
            AssetLoadFailure.DeserializeFailed,
            $"{AssetDisplayName} artifact for '{source.ProjectPath}' is invalid: {error.Message}",
            error
        );

    /// <summary>Creates the failure for an unreadable artifact.</summary>
    protected virtual AssetLoadException ArtifactUnreadable(
        in AssetLoadSource source,
        Exception error
    ) =>
        new(
            AssetLoadFailure.DeserializeFailed,
            $"{AssetDisplayName} artifact for '{source.ProjectPath}' cannot be read: {error.Message}",
            error
        );

    /// <summary>Creates the failure for a missing header.</summary>
    protected virtual AssetLoadException HeaderMissing(in AssetLoadSource source) =>
        new(
            AssetLoadFailure.DeserializeFailed,
            $"{AssetDisplayName} header missing for '{source.ProjectPath}'. Reimport the asset."
        );

    /// <summary>Creates the failure for an invalid header document.</summary>
    protected virtual AssetLoadException HeaderInvalid(
        in AssetLoadSource source,
        Exception error
    ) =>
        new(
            AssetLoadFailure.DeserializeFailed,
            $"{AssetDisplayName} header for '{source.ProjectPath}' is invalid: {error.Message}",
            error
        );

    /// <summary>Creates the failure for an artifact whose payload has the wrong size.</summary>
    protected virtual AssetLoadException PayloadSizeMismatch(
        in AssetLoadSource source,
        TData data,
        int expectedBytes,
        long actualBytes
    ) =>
        new(
            AssetLoadFailure.DeserializeFailed,
            $"{AssetDisplayName} payload for '{source.ProjectPath}' has {actualBytes} bytes, "
                + DescribePayloadSizeMismatch(data, expectedBytes, actualBytes)
        );

    /// <summary>Requires the artifact path to exist.</summary>
    protected void RequireArtifact(in AssetLoadSource source)
    {
        if (string.IsNullOrEmpty(source.ArtifactPath) || !File.Exists(source.ArtifactPath))
            throw ArtifactMissing(in source);
    }

    /// <summary>Reads and decodes the artifact JSON.</summary>
    protected T DecodeArtifact<T>(in AssetLoadSource source)
        where T : class
    {
        RequireArtifact(in source);

        try
        {
            return JsonCodec.Decode<T>(File.ReadAllBytes(source.ArtifactPath), source.ProjectPath);
        }
        catch (InvalidDataException error)
        {
            throw ArtifactInvalid(in source, error);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw ArtifactUnreadable(in source, error);
        }
    }

    /// <summary>Decodes the required header JSON.</summary>
    protected T DecodeHeader<T>(in AssetLoadSource source)
        where T : class
    {
        if (string.IsNullOrEmpty(source.Header))
            throw HeaderMissing(in source);

        try
        {
            return JsonCodec.Decode<T>(Encoding.UTF8.GetBytes(source.Header), source.ProjectPath);
        }
        catch (InvalidDataException error)
        {
            throw HeaderInvalid(in source, error);
        }
    }

    /// <summary>Reads the artifact payload into a pooled buffer and checks its length.</summary>
    protected byte[] ReadArtifactPayload(in AssetLoadSource source, TData data, int expectedBytes)
    {
        RequireArtifact(in source);

        byte[] buffer = PayloadPool.Rent(expectedBytes);
        try
        {
            using var stream = new FileStream(
                source.ArtifactPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read
            );

            long length = stream.Length;
            if (length != expectedBytes)
                throw PayloadSizeMismatch(in source, data, expectedBytes, length);

            stream.ReadExactly(buffer.AsSpan(0, expectedBytes));
            return buffer;
        }
        catch (AssetLoadException)
        {
            PayloadPool.Return(buffer);
            throw;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            PayloadPool.Return(buffer);
            throw ArtifactUnreadable(in source, error);
        }
    }
}
