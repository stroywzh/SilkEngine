using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Asset.Internal;
using SilkEngine.Scenes;

namespace SilkEngine.Asset.Internal.Serializer;

/// <summary>Runtime scene serializer: decodes the scene document from the content-addressed artifact.</summary>
internal sealed class SceneSerializer : AssetSerializerBase<SceneData, SceneAsset>
{
    public override AssetTypeId Type => AssetTypeIds.Scene;

    protected override string AssetDisplayName => "Scene";

    protected override void Validate(SceneData data, in AssetLoadSource source)
    {
        SceneGraphValidator.ValidateScene(
            data,
            $"Scene '{source.ProjectPath}'",
            PrefabReferenceMode.Handle,
            static message => new AssetLoadException(AssetLoadFailure.DeserializeFailed, message)
        );

        if (string.IsNullOrEmpty(source.Header))
            return;

        SceneHeaderData header = DecodeHeader<SceneHeaderData>(in source);
        if (header.EntityCount != data.Entities.Count)
        {
            throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Scene header for '{source.ProjectPath}' reports {header.EntityCount} entities, "
                    + $"the artifact has {data.Entities.Count}. Reimport the asset."
            );
        }
    }

    protected override SceneAsset CreateAsset(AssetHandle handle, SceneData data) =>
        new(handle, data);
}
