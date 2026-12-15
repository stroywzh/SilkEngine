using System.IO;
using System.Text;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Asset.Payload;
using SilkEngine.Scenes;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Asset.Internal.Serializer;

/// <summary>Runtime scene serializer: decodes the scene document from the content-addressed artifact.</summary>
internal sealed class SceneSerializer : IAssetSerializer
{
    public AssetTypeId Type => AssetTypeIds.Scene;

    public Type AssetClrType => typeof(SceneAsset);

    // Thread-pool thread only: reads the artifact and returns a draft; the engine registers it.
    public AssetDraft Deserialize(in AssetLoadSource source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source.ProjectPath);

        if (string.IsNullOrEmpty(source.ArtifactPath) || !File.Exists(source.ArtifactPath))
        {
            throw new AssetLoadException(
                AssetLoadFailure.ArtifactMissing,
                $"Scene artifact missing for '{source.ProjectPath}'. Reimport the asset."
            );
        }

        SceneData data;
        try
        {
            data = JsonCodec.Decode<SceneData>(
                File.ReadAllBytes(source.ArtifactPath),
                source.ProjectPath
            );
        }
        catch (InvalidDataException error)
        {
            throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Scene artifact for '{source.ProjectPath}' is invalid: {error.Message}",
                error
            );
        }

        Validate(data, source);

        return new AssetDraft(new EmptyPayload())
        {
            AssetFactory = handle => new SceneAsset(handle, data),
        };
    }

    private static void Validate(SceneData data, in AssetLoadSource source)
    {
        SceneGraphValidator.ValidateScene(
            data,
            $"Scene '{source.ProjectPath}'",
            PrefabReferenceMode.Guid,
            static message => new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                message
            )
        );

        if (string.IsNullOrEmpty(source.Header))
            return;
        SceneHeaderData header;
        try
        {
            header = JsonCodec.Decode<SceneHeaderData>(
                Encoding.UTF8.GetBytes(source.Header),
                source.ProjectPath
            );
        }
        catch (InvalidDataException error)
        {
            throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Scene header for '{source.ProjectPath}' is invalid: {error.Message}",
                error
            );
        }

        if (header.EntityCount != data.Entities.Count)
        {
            throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Scene header for '{source.ProjectPath}' reports {header.EntityCount} entities, "
                    + $"the artifact has {data.Entities.Count}. Reimport the asset."
            );
        }
    }
}
