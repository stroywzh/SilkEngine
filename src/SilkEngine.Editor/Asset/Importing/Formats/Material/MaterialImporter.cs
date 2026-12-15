using System.IO;
using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Infrastructure.IO;
using SilkEngine.Editor.Asset.Sidecars;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Editor.Asset.Importing.Formats.Material;

/// <summary>Editor source document for a <c>.material</c>: referenced asset paths and the base color.</summary>
/// <remarks>References are project-relative source paths; the artifact stores the identities their sidecars resolve
/// to, so the runtime never depends on source paths.</remarks>
internal sealed class MaterialSource
{
    public string Shader { get; init; } = string.Empty;
    public float[] BaseColor { get; init; } = [1f, 1f, 1f, 1f];
    public string? MainTexture { get; init; }
}

/// <summary>Imports material sources into the project's artifact store and sidecar.</summary>
/// <remarks>The importer resolves the shader and main texture paths through their sidecars; a missing source or an
/// unreadable sidecar fails the import instead of writing a dangling identity.</remarks>
internal static class MaterialImporter
{
    /// <summary>Importer version.</summary>
    public const int ImporterVersion = MaterialSidecar.CurrentImporterVersion;

    /// <summary>Imports the material source; <paramref name="force"/> skips the up-to-date check.</summary>
    public static AssetImportResult Import(string sourcePath, ProjectLayout layout, bool force)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(layout);

        AssetImportPipeline<MaterialSidecar> import = AssetImportPipeline<MaterialSidecar>.Begin(
            sourcePath,
            "material",
            layout,
            MaterialSidecar.Store
        );

        MaterialSource source;
        try
        {
            source = JsonCodec.Decode<MaterialSource>(
                File.ReadAllBytes(import.FullSourcePath),
                import.FullSourcePath
            );
        }
        catch (InvalidDataException error)
        {
            throw new InvalidDataException(
                $"Material source '{import.FullSourcePath}' is invalid: {error.Message}",
                error
            );
        }

        if (string.IsNullOrWhiteSpace(source.Shader))
            throw new InvalidDataException(
                $"Material '{import.FullSourcePath}' must reference a shader."
            );

        float[] baseColor = ValidateBaseColor(source.BaseColor, import.FullSourcePath);

        ResolvedAssetReference shader = AssetReferenceResolver.Resolve(
            layout,
            source.Shader,
            AssetReferenceKind.Shader
        );

        ResolvedAssetReference? mainTexture = null;
        if (!string.IsNullOrWhiteSpace(source.MainTexture))
        {
            mainTexture = AssetReferenceResolver.Resolve(
                layout,
                source.MainTexture,
                AssetReferenceKind.Texture
            );
        }

        string shaderGuid = shader.Guid.ToString();
        string mainTexturePath = mainTexture?.LogicalPath ?? string.Empty;
        string mainTextureGuid = mainTexture?.Guid.ToString() ?? string.Empty;

        if (
            !force
            && import.Existing is { } existing
            && import.IsCurrent(
                existing,
                MaterialSidecar.CurrentSchemaVersion,
                MaterialSidecar.MaterialImporterName,
                MaterialSidecar.CurrentImporterVersion
            )
            && string.Equals(existing.ShaderPath, shader.LogicalPath, StringComparison.Ordinal)
            && string.Equals(existing.ShaderGuid, shaderGuid, StringComparison.Ordinal)
            && string.Equals(existing.MainTexturePath, mainTexturePath, StringComparison.Ordinal)
            && string.Equals(existing.MainTextureGuid, mainTextureGuid, StringComparison.Ordinal)
        )
        {
            return import.Current(existing);
        }

        var data = new MaterialData
        {
            Shader = shaderGuid,
            BaseColor = baseColor,
            MainTexture = mainTextureGuid,
        };

        byte[] artifactBytes = JsonCodec.Encode(data, humanReadable: false);
        return import.Commit(
            artifactBytes,
            (guid, artifact) =>
                new MaterialSidecar
                {
                    Source = import.SourceName,
                    SourceHash = import.SourceHash,
                    Guid = guid,
                    Artifact = artifact,
                    ShaderPath = shader.LogicalPath,
                    ShaderGuid = shaderGuid,
                    MainTexturePath = mainTexturePath,
                    MainTextureGuid = mainTextureGuid,
                }
        );
    }

    internal static void Validate(MaterialData data, string sourcePath)
    {
        if (!AssetGuid.TryParse(data.Shader, out AssetGuid shader) || !shader.IsValid)
            throw new InvalidDataException(
                $"Material '{sourcePath}' has an invalid shader reference."
            );

        ValidateBaseColor(data.BaseColor, sourcePath);

        if (
            !string.IsNullOrWhiteSpace(data.MainTexture)
            && (!AssetGuid.TryParse(data.MainTexture, out AssetGuid texture) || !texture.IsValid)
        )
        {
            throw new InvalidDataException(
                $"Material '{sourcePath}' has an invalid mainTexture reference."
            );
        }
    }

    private static float[] ValidateBaseColor(float[]? values, string sourcePath)
    {
        if (values is null || values.Length != 4)
            throw new InvalidDataException(
                $"Material '{sourcePath}' baseColor must have four components."
            );

        var color = new float[4];
        for (int i = 0; i < color.Length; i++)
        {
            if (!float.IsFinite(values[i]))
                throw new InvalidDataException(
                    $"Material '{sourcePath}' baseColor components must be finite."
                );

            color[i] = values[i];
        }

        return color;
    }
}
