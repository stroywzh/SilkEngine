using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Asset.Internal;

namespace SilkEngine.Asset.Internal.Serializer;
internal sealed record MaterialContent(
    AssetHandle<Shader> Shader,
    AssetHandle<Texture> MainTexture,
    Color BaseColor
);

/// <summary>Runtime material serializer: decodes shader/texture identities and the base color from the artifact.</summary>
internal sealed class MaterialSerializer : AssetSerializerBase<MaterialContent, Material>
{

    public override AssetTypeId Type => AssetTypeIds.Material;

    protected override MaterialContent LoadData(in AssetLoadSource source)
    {
        MaterialData data = DecodeArtifact<MaterialData>(in source);

        AssetGuid shader = ParseGuid(data.Shader, required: true, source.ProjectPath, "shader");
        AssetGuid mainTexture = ParseGuid(
            data.MainTexture,
            required: false,
            source.ProjectPath,
            "mainTexture"
        );
        Color baseColor = ParseColor(data.BaseColor, source.ProjectPath);

        AssetHandle<Shader> shaderRef = AssetHandleCodec.CreateReference<Shader>(shader);
        AssetHandle<Texture> textureRef = mainTexture.IsValid
            ? AssetHandleCodec.CreateReference<Texture>(mainTexture)
            : AssetHandle<Texture>.Invalid;

        return new MaterialContent(shaderRef, textureRef, baseColor);
    }

    protected override Material CreateAsset(AssetHandle handle, MaterialContent data) =>
        new(handle, data.Shader, data.MainTexture, data.BaseColor);

    private static AssetGuid ParseGuid(
        string? text,
        bool required,
        string projectPath,
        string field
    )
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            if (!required)
                return AssetGuid.Invalid;

            throw Invalid(projectPath, $"field '{field}' is missing");
        }

        if (!AssetGuid.TryParse(text, out AssetGuid guid) || !guid.IsValid)
            throw Invalid(projectPath, $"field '{field}' is not an asset GUID");

        return guid;
    }

    private static Color ParseColor(float[]? values, string projectPath)
    {
        if (values is null || values.Length != 4)
            throw Invalid(projectPath, "baseColor must have four components");

        foreach (float value in values)
        {
            if (!float.IsFinite(value))
                throw Invalid(projectPath, "baseColor components must be finite");
        }

        return new Color(values[0], values[1], values[2], values[3]);
    }

    private static AssetLoadException Invalid(string projectPath, string reason) =>
        new(
            AssetLoadFailure.DeserializeFailed,
            $"Material '{projectPath}' is invalid: {reason}. Reimport the asset."
        );
}
