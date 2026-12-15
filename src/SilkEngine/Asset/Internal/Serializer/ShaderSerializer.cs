using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Asset.Internal;

namespace SilkEngine.Asset.Internal.Serializer;

/// <summary>Runtime shader serializer: decodes the two-stage source artifact; it never compiles shaders.</summary>
internal sealed class ShaderSerializer : AssetSerializerBase<ShaderData, Shader>
{
    public override AssetTypeId Type => AssetTypeIds.Shader;

    protected override void Validate(ShaderData data, in AssetLoadSource source)
    {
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
    }

    protected override Shader CreateAsset(AssetHandle handle, ShaderData data) => new(handle, data);
}
