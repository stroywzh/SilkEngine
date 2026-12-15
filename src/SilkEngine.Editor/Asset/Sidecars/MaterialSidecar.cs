using SilkEngine.Asset;
using SilkEngine.Editor.Asset.Importing;

namespace SilkEngine.Editor.Asset.Sidecars;

/// <summary>Material import record: identity, artifact reference and the resolved shader/texture identities.</summary>
internal sealed class MaterialSidecar : IImportSidecar
{
    public const int CurrentSchemaVersion = 1;
    public const string TypeName = "material";
    public const string MaterialImporterName = "material";
    public const int CurrentImporterVersion = 1;

    private static readonly SidecarFileStore<MaterialSidecar> s_store = new(Validate);

    /// <summary>Reader/writer for material sidecars.</summary>
    public static SidecarFileStore<MaterialSidecar> Store => s_store;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public string AssetType { get; init; } = TypeName;
    public string Source { get; init; } = string.Empty;
    public string SourceHash { get; init; } = string.Empty;
    public string Guid { get; init; } = string.Empty;
    public string Importer { get; init; } = MaterialImporterName;
    public int ImporterVersion { get; init; } = CurrentImporterVersion;
    public ArtifactRef? Artifact { get; init; }

    /// <summary>Project-relative shader path written in the source and the identity it resolved to.</summary>
    public string ShaderPath { get; init; } = string.Empty;
    public string ShaderGuid { get; init; } = string.Empty;

    /// <summary>Project-relative main texture path (empty when untextured) and the identity it resolved to.</summary>
    public string MainTexturePath { get; init; } = string.Empty;
    public string MainTextureGuid { get; init; } = string.Empty;

    public override string ToString()
    {
        string artifact =
            Artifact is { } value ? $"{Shorten(value.Hash)}({value.Length} B)" : "none";

        return $"[material] Info: \n -Source='{Source}' \n -Shader='{ShaderPath}' ({ShaderGuid}) "
            + $"\n -MainTexture='{MainTexturePath}' ({MainTextureGuid}) \n -Guid={Guid} "
            + $"\n -Artifact={artifact} \n -Importer={Importer}/ver:{ImporterVersion} "
            + $"\n -schema={SchemaVersion} \n -SourceHash={Shorten(SourceHash)}";
    }

    private static string Shorten(string value) =>
        value.Length <= 12 ? value : value[..12] + "…";

    private static void Validate(MaterialSidecar sidecar, string sidecarPath)
    {
        if (sidecar.SchemaVersion != CurrentSchemaVersion)
            throw new InvalidDataException(
                $"Unsupported schemaVersion {sidecar.SchemaVersion} in '{sidecarPath}' (expected {CurrentSchemaVersion})."
            );

        if (!string.Equals(sidecar.AssetType, TypeName, StringComparison.Ordinal))
            throw new InvalidDataException(
                $"Unexpected assetType '{sidecar.AssetType}' in '{sidecarPath}' (expected '{TypeName}')."
            );

        if (string.IsNullOrWhiteSpace(sidecar.Source))
            throw new InvalidDataException($"Missing source in material sidecar '{sidecarPath}'.");

        if (!AssetGuid.TryParse(sidecar.Guid, out AssetGuid guid) || !guid.IsValid)
            throw new InvalidDataException(
                $"Missing or invalid guid in material sidecar '{sidecarPath}'."
            );

        if (string.IsNullOrWhiteSpace(sidecar.Importer) || sidecar.ImporterVersion <= 0)
            throw new InvalidDataException(
                $"Missing importer or importer version in material sidecar '{sidecarPath}'."
            );

        if (sidecar.Artifact is null)
            throw new InvalidDataException($"Missing artifact in material sidecar '{sidecarPath}'.");

        if (string.IsNullOrWhiteSpace(sidecar.ShaderPath))
            throw new InvalidDataException(
                $"Missing shader path in material sidecar '{sidecarPath}'."
            );

        if (!AssetGuid.TryParse(sidecar.ShaderGuid, out AssetGuid shader) || !shader.IsValid)
            throw new InvalidDataException(
                $"Missing or invalid shader guid in material sidecar '{sidecarPath}'."
            );

        if (string.IsNullOrWhiteSpace(sidecar.MainTexturePath))
        {
            if (!string.IsNullOrWhiteSpace(sidecar.MainTextureGuid))
                throw new InvalidDataException(
                    $"Material sidecar '{sidecarPath}' has a main texture guid without a path."
                );

            return;
        }

        if (
            !AssetGuid.TryParse(sidecar.MainTextureGuid, out AssetGuid texture)
            || !texture.IsValid
        )
            throw new InvalidDataException(
                $"Missing or invalid main texture guid in material sidecar '{sidecarPath}'."
            );
    }
}
