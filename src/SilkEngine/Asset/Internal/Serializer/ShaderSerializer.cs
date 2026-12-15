using System.IO;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Asset.Payload;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Asset.Internal.Serializer;

/// <summary>Runtime shader serializer: decodes the two-stage source artifact; it never compiles shaders.</summary>
internal sealed class ShaderSerializer : IAssetSerializer
{
    public AssetTypeId Type => AssetTypeIds.Shader;

    public Type AssetClrType => typeof(Shader);

    public AssetDraft Deserialize(in AssetLoadSource source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source.ProjectPath);

        if (string.IsNullOrEmpty(source.ArtifactPath) || !File.Exists(source.ArtifactPath))
        {
            throw new AssetLoadException(
                AssetLoadFailure.ArtifactMissing,
                $"Shader artifact missing for '{source.ProjectPath}'. Reimport the asset."
            );
        }

        ShaderData data;
        try
        {
            data = JsonCodec.Decode<ShaderData>(
                File.ReadAllBytes(source.ArtifactPath),
                source.ProjectPath
            );
        }
        catch (InvalidDataException error)
        {
            throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Shader artifact for '{source.ProjectPath}' is invalid: {error.Message}",
                error
            );
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Shader artifact for '{source.ProjectPath}' cannot be read: {error.Message}",
                error
            );
        }

        if (
            string.IsNullOrWhiteSpace(data.VertexSource)
            || string.IsNullOrWhiteSpace(data.FragmentSource)
        )
        {
            throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Shader '{source.ProjectPath}' must declare a vertex and a fragment stage. Reimport the asset."
            );
        }

        return new AssetDraft(new EmptyPayload())
        {
            AssetFactory = handle => new Shader(handle, data),
        };
    }
}
