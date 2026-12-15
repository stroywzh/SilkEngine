using SilkEngine.Asset;
using SilkEngine.Editor.Asset.Importing;

namespace SilkEngine.Editor.Asset.Sidecars;

/// <summary>Prefab import record: identity, artifact reference, entity count and resolved asset references.</summary>
internal sealed class PrefabSidecar : IImportSidecar
{
    public const int CurrentSchemaVersion = 1;
    public const string TypeName = "prefab";
    public const string PrefabImporterName = "prefab";
    public const int CurrentImporterVersion = 1;

    private static readonly SidecarFileStore<PrefabSidecar> s_store = new(Validate);

    /// <summary>Reader/writer for prefab sidecars.</summary>
    public static SidecarFileStore<PrefabSidecar> Store => s_store;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public string AssetType { get; init; } = TypeName;
    public string Source { get; init; } = string.Empty;
    public string SourceHash { get; init; } = string.Empty;
    public string Guid { get; init; } = string.Empty;
    public string Importer { get; init; } = PrefabImporterName;
    public int ImporterVersion { get; init; } = CurrentImporterVersion;
    public ArtifactRef? Artifact { get; init; }
    public int EntityCount { get; init; }
    public int RootLocalId { get; init; }

    /// <summary>Project-relative asset paths referenced by the prefab source and the identities they resolved to.</summary>
    public Dictionary<string, string> References { get; init; } = new();

    public override string ToString()
    {
        string artifact =
            Artifact is { } value ? $"{Shorten(value.Hash)}({value.Length} B)" : "none";

        return $"[prefab] Info: \n -Source='{Source}' \n -Entities={EntityCount} "
            + $"\n -Root={RootLocalId} \n -Guid={Guid} \n -Artifact={artifact} "
            + $"\n -Importer={Importer}/ver:{ImporterVersion} \n -schema={SchemaVersion} "
            + $"\n -SourceHash={Shorten(SourceHash)}";
    }

    private static string Shorten(string value) =>
        value.Length <= 12 ? value : value[..12] + "…";

    private static void Validate(PrefabSidecar sidecar, string sidecarPath)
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
            throw new InvalidDataException($"Missing source in prefab sidecar '{sidecarPath}'.");

        if (!AssetGuid.TryParse(sidecar.Guid, out AssetGuid guid) || !guid.IsValid)
            throw new InvalidDataException($"Missing or invalid guid in prefab sidecar '{sidecarPath}'.");

        if (string.IsNullOrWhiteSpace(sidecar.Importer) || sidecar.ImporterVersion <= 0)
            throw new InvalidDataException(
                $"Missing importer or importer version in prefab sidecar '{sidecarPath}'."
            );

        if (sidecar.Artifact is null)
            throw new InvalidDataException($"Missing artifact in prefab sidecar '{sidecarPath}'.");

        if (sidecar.EntityCount <= 0)
            throw new InvalidDataException(
                $"Prefab sidecar '{sidecarPath}' must contain at least one entity."
            );

        if (sidecar.RootLocalId < 0)
            throw new InvalidDataException(
                $"Negative root local id in prefab sidecar '{sidecarPath}'."
            );

        if (sidecar.References is null)
            throw new InvalidDataException(
                $"Missing references map in prefab sidecar '{sidecarPath}'."
            );

        foreach (KeyValuePair<string, string> reference in sidecar.References)
        {
            if (string.IsNullOrWhiteSpace(reference.Key))
                throw new InvalidDataException(
                    $"Empty asset reference path in prefab sidecar '{sidecarPath}'."
                );

            if (!AssetGuid.TryParse(reference.Value, out AssetGuid referenceGuid) || !referenceGuid.IsValid)
                throw new InvalidDataException(
                    $"Invalid asset reference guid for '{reference.Key}' in prefab sidecar '{sidecarPath}'."
                );
        }
    }
}
