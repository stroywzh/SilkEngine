using SilkEngine.Asset;
using SilkEngine.Editor.Asset.Importing;

namespace SilkEngine.Editor.Asset.Sidecars;

/// <summary>Scene import record: identity, artifact reference and the entity count of the document.</summary>
internal sealed class SceneSidecar : IImportSidecar
{
    string IImportSidecar.AssetType => "scene";

    public const int CurrentSchemaVersion = 1;
    public const string SceneImporterName = "scene";
    public const int CurrentImporterVersion = 1;

    private static readonly SidecarFileStore<SceneSidecar> s_store = new(Validate);

    /// <summary>Reader/writer for scene sidecars.</summary>
    public static SidecarFileStore<SceneSidecar> Store => s_store;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public string Source { get; init; } = string.Empty;
    public string SourceHash { get; init; } = string.Empty;
    public string Guid { get; init; } = string.Empty;
    public string Importer { get; init; } = SceneImporterName;
    public int ImporterVersion { get; init; } = CurrentImporterVersion;
    public ArtifactRef? Artifact { get; init; }
    public int EntityCount { get; init; }

    /// <summary>Project-relative asset paths referenced by the scene source and the identities they resolved to.</summary>
    public Dictionary<string, string> References { get; init; } = new();

    public override string ToString()
    {
        string artifact =
            Artifact is { } value ? $"{Shorten(value.Hash)}({value.Length} B)" : "none";

        return $"[scene] Info: \n -Source='{Source}' \n -Entities={EntityCount} "
            + $"\n -Guid={Guid} \n -Artifact={artifact} \n -Importer={Importer}/ver:{ImporterVersion} "
            + $"\n -schema={SchemaVersion} \n -SourceHash={Shorten(SourceHash)}";
    }

    private static string Shorten(string value) =>
        value.Length <= 12 ? value : value[..12] + "…";

    private static void Validate(SceneSidecar sidecar, string sidecarPath)
    {
        if (sidecar.SchemaVersion != CurrentSchemaVersion)
            throw new InvalidDataException(
                $"Unsupported schemaVersion {sidecar.SchemaVersion} in '{sidecarPath}' (expected {CurrentSchemaVersion})."
            );

        if (string.IsNullOrWhiteSpace(sidecar.Source))
            throw new InvalidDataException($"Missing source in scene sidecar '{sidecarPath}'.");

        if (!AssetGuid.TryParse(sidecar.Guid, out AssetGuid guid) || !guid.IsValid)
            throw new InvalidDataException($"Missing or invalid guid in scene sidecar '{sidecarPath}'.");

        if (string.IsNullOrWhiteSpace(sidecar.Importer) || sidecar.ImporterVersion <= 0)
            throw new InvalidDataException(
                $"Missing importer or importer version in scene sidecar '{sidecarPath}'."
            );

        if (sidecar.Artifact is null)
            throw new InvalidDataException($"Missing artifact in scene sidecar '{sidecarPath}'.");

        if (sidecar.EntityCount < 0)
            throw new InvalidDataException(
                $"Negative entity count in scene sidecar '{sidecarPath}'."
            );

        if (sidecar.References is null)
            throw new InvalidDataException($"Missing references map in scene sidecar '{sidecarPath}'.");

        foreach (KeyValuePair<string, string> reference in sidecar.References)
        {
            if (string.IsNullOrWhiteSpace(reference.Key))
                throw new InvalidDataException(
                    $"Empty asset reference path in scene sidecar '{sidecarPath}'."
                );

            if (!AssetGuid.TryParse(reference.Value, out AssetGuid referenceGuid) || !referenceGuid.IsValid)
                throw new InvalidDataException(
                    $"Invalid asset reference guid for '{reference.Key}' in scene sidecar '{sidecarPath}'."
                );
        }
    }
}
