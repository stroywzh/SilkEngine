using System.IO;
using System.Text;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Asset.Payload;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Asset.Internal.Serializer;

/// <summary>Runtime texture serializer: header plus content-addressed artifact, no sidecar or source read.</summary>
internal sealed class TextureSerializer : IAssetSerializer
{
    public AssetTypeId Type => AssetTypeIds.Texture;

    public Type AssetClrType => typeof(Texture);

    // Thread-pool thread only: reads the table header and streams the artifact into a pooled buffer, then returns
    // a draft; the engine registers and binds it.
    public AssetDraft Deserialize(in AssetLoadSource source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source.ProjectPath);

        if (string.IsNullOrEmpty(source.Header))
        {
            throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Texture header missing for '{source.ProjectPath}'. Reimport the asset."
            );
        }

        if (string.IsNullOrEmpty(source.ArtifactPath) || !File.Exists(source.ArtifactPath))
        {
            throw new AssetLoadException(
                AssetLoadFailure.ArtifactMissing,
                $"Texture artifact missing for '{source.ProjectPath}'. Reimport the asset."
            );
        }

        TextureData data;
        try
        {
            data = JsonCodec.Decode<TextureData>(
                Encoding.UTF8.GetBytes(source.Header),
                source.ProjectPath
            );
        }
        catch (InvalidDataException error)
        {
            throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Texture header for '{source.ProjectPath}' is invalid: {error.Message}",
                error
            );
        }

        int expected = data.ExpectedPayloadBytes;
        byte[] pixels = PayloadPool.Rent(expected);
        try
        {
            using var stream = new FileStream(
                source.ArtifactPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read
            );

            long length = stream.Length;
            if (length != expected)
            {
                throw new AssetLoadException(
                    AssetLoadFailure.DeserializeFailed,
                    $"Texture payload for '{source.ProjectPath}' has {length} bytes, "
                        + $"expected {expected} (RGBA32 {data.Width}x{data.Height})."
                );
            }

            stream.ReadExactly(pixels.AsSpan(0, expected));
        }
        catch (AssetLoadException)
        {
            PayloadPool.Return(pixels);
            throw;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            PayloadPool.Return(pixels);
            throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Texture artifact for '{source.ProjectPath}' cannot be read: {error.Message}",
                error
            );
        }

        var payload = new TexturePayload(pixels, expected);

        return new AssetDraft(payload)
        {
            AssetFactory = handle => new Texture(handle, data),
        };
    }
}
