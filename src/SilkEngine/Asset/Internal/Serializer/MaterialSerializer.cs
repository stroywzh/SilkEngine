using System.IO;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Asset.Payload;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Asset.Internal.Serializer;

/// <summary>Runtime material serializer: decodes shader/texture identities and the base color from the artifact.</summary>
internal sealed class MaterialSerializer : IAssetSerializer
{
    public AssetTypeId Type => AssetTypeIds.Material;

    public Type AssetClrType => typeof(Material);

    public AssetDraft Deserialize(in AssetLoadSource source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source.ProjectPath);

        if (string.IsNullOrEmpty(source.ArtifactPath) || !File.Exists(source.ArtifactPath))
        {
            throw new AssetLoadException(
                AssetLoadFailure.ArtifactMissing,
                $"Material artifact missing for '{source.ProjectPath}'. Reimport the asset."
            );
        }

        MaterialData data;
        try
        {
            data = JsonCodec.Decode<MaterialData>(
                File.ReadAllBytes(source.ArtifactPath),
                source.ProjectPath
            );
        }
        catch (InvalidDataException error)
        {
            throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Material artifact for '{source.ProjectPath}' is invalid: {error.Message}",
                error
            );
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new AssetLoadException(
                AssetLoadFailure.DeserializeFailed,
                $"Material artifact for '{source.ProjectPath}' cannot be read: {error.Message}",
                error
            );
        }

        AssetGuid shader = ParseGuid(data.Shader, required: true, source.ProjectPath, "shader");
        AssetGuid mainTexture = ParseGuid(
            data.MainTexture,
            required: false,
            source.ProjectPath,
            "mainTexture"
        );
        Color baseColor = ParseColor(data.BaseColor, source.ProjectPath);

        var shaderRef = new AssetRef<Shader>(shader);
        var textureRef = mainTexture.IsValid
            ? new AssetRef<Texture>(mainTexture)
            : default;

        return new AssetDraft(new EmptyPayload())
        {
            AssetFactory = handle => new Material(handle, shaderRef, textureRef, baseColor),
        };
    }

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
