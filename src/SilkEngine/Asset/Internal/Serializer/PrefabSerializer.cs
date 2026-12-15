using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Asset.Internal;
using SilkEngine.Scenes;

namespace SilkEngine.Asset.Internal.Serializer;

/// <summary>Runtime prefab serializer: decodes the object graph from the content-addressed artifact.</summary>
internal sealed class PrefabSerializer : AssetSerializerBase<PrefabData, Prefab>
{
    public override AssetTypeId Type => AssetTypeIds.Prefab;

    protected override void Validate(PrefabData data, in AssetLoadSource source)
    {
        SceneGraphValidator.ValidatePrefab(
            data,
            $"Prefab '{source.ProjectPath}'",
            static message => new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"{message} Reimport the asset."
            )
        );
    }

    protected override Prefab CreateAsset(AssetHandle handle, PrefabData data) => new(handle, data);
}
