using SilkEngine.Asset;
using SilkEngine.Editor.Asset.Importing;

namespace SilkEngine.Editor.Asset.Sidecars;

/// <summary>Shader import record: identity, artifact reference and the source hash of the two-stage shader document.</summary>
internal sealed class ShaderSidecar : IImportSidecar
{
    public const int CurrentSchemaVersion = 1;
    public const string TypeName = "shader";
    public const string ShaderImporterName = "shader";
    public const int CurrentImporterVersion = 1;

    private static readonly SidecarFileStore<ShaderSidecar> s_store = new(Validate);

    /// <summary>Reader/writer for shader sidecars.</summary>
    public static SidecarFileStore<ShaderSidecar> Store => s_store;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public string AssetType { get; init; } = TypeName;
    public string Source { get; init; } = string.Empty;
    public string SourceHash { get; init; } = string.Empty;
    public string Guid { get; init; } = string.Empty;
    public string Importer { get; init; } = ShaderImporterName;
    public int ImporterVersion { get; init; } = CurrentImporterVersion;
    public ArtifactRef? Artifact { get; init; }

    public override string ToString()
    {
        string artifact =
            Artifact is { } value ? $"{Shorten(value.Hash)}({value.Length} B)" : "none";

        return $"[shader] Info: \n -Source='{Source}' \n -Guid={Guid} \n -Artifact={artifact} "
            + $"\n -Importer={Importer}/ver:{ImporterVersion} \n -schema={SchemaVersion} "
            + $"\n -SourceHash={Shorten(SourceHash)}";
    }

    private static string Shorten(string value) =>
        value.Length <= 12 ? value : value[..12] + "…";

    private static void Validate(ShaderSidecar sidecar, string sidecarPath)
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
            throw new InvalidDataException($"Missing source in shader sidecar '{sidecarPath}'.");

        if (!AssetGuid.TryParse(sidecar.Guid, out AssetGuid guid) || !guid.IsValid)
            throw new InvalidDataException($"Missing or invalid guid in shader sidecar '{sidecarPath}'.");

        if (string.IsNullOrWhiteSpace(sidecar.Importer) || sidecar.ImporterVersion <= 0)
            throw new InvalidDataException(
                $"Missing importer or importer version in shader sidecar '{sidecarPath}'."
            );

        if (sidecar.Artifact is null)
            throw new InvalidDataException($"Missing artifact in shader sidecar '{sidecarPath}'.");
    }
}
