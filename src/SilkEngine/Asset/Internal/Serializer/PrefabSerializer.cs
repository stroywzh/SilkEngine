using System.IO;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Asset.Payload;
using SilkEngine.Scenes;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Asset.Internal.Serializer;

/// <summary>Runtime prefab serializer: decodes the object graph from the content-addressed artifact.</summary>
internal sealed class PrefabSerializer : IAssetSerializer
{
    public AssetTypeId Type => AssetTypeIds.Prefab;

    public Type AssetClrType => typeof(Prefab);

    public AssetDraft Deserialize(in AssetLoadSource source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source.ProjectPath);

        if (string.IsNullOrEmpty(source.ArtifactPath) || !File.Exists(source.ArtifactPath))
        {
            throw new AssetLoadException(
                AssetLoadFailure.ArtifactMissing,
                $"Prefab artifact missing for '{source.ProjectPath}'. Reimport the asset."
            );
        }

        PrefabData data;
        try
        {
            data = JsonCodec.Decode<PrefabData>(
                File.ReadAllBytes(source.ArtifactPath),
                source.ProjectPath
            );
        }
        catch (InvalidDataException error)
        {
            throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Prefab artifact for '{source.ProjectPath}' is invalid: {error.Message}",
                error
            );
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Prefab artifact for '{source.ProjectPath}' cannot be read: {error.Message}",
                error
            );
        }

        Validate(data, source.ProjectPath);

        return new AssetDraft(new EmptyPayload())
        {
            AssetFactory = handle => new Prefab(handle, data),
        };
    }

    private static void Validate(PrefabData data, string projectPath)
    {
        SceneGraphValidator.ValidatePrefab(
            data,
            $"Prefab '{projectPath}'",
            static message => new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"{message} Reimport the asset."
            )
        );
    }
}
