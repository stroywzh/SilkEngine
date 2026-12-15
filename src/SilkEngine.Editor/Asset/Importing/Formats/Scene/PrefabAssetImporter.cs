using System.IO;
using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Editor.Asset.Abstractions;
using SilkEngine.Editor.Asset.Sidecars;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Editor.Asset.Importing.Formats.Scene;

/// <summary>Importer for prefab sources (<c>.prefab</c> JSON object graphs).</summary>
internal sealed class PrefabAssetImporter : IAssetImporter
{
    /// <summary>Prefab file extension.</summary>
    public const string PrefabExtension = ".prefab";

    /// <inheritdoc />
    public string Extension => PrefabExtension;

    /// <inheritdoc />
    public AssetReferenceKind ReferenceKind => AssetReferenceKind.Prefab;

    /// <inheritdoc />
    public int ImportPriority => 2;

    /// <inheritdoc />
    public string ReadSidecarGuid(string sidecarPath) =>
        PrefabSidecar.Store.Read(sidecarPath).Guid;

    /// <inheritdoc />
    public AssetImportResult Import(string sourcePath, ProjectLayout layout, bool force) =>
        PrefabImporter.Import(sourcePath, layout, force);

    /// <inheritdoc />
    public bool TryCreateEntry(
        ProjectLayout layout,
        string sourcePath,
        out AssetTableEntryData entry
    )
    {
        entry = null!;

        string sidecarPath = SidecarPath.ForSource(sourcePath);
        if (!File.Exists(sidecarPath))
        {
            Log.Debug($"Skipping source '{sourcePath}': no sidecar found.");
            return false;
        }

        PrefabSidecar sidecar;
        try
        {
            sidecar = PrefabSidecar.Store.Read(sidecarPath);
        }
        catch (Exception error) when (error is InvalidDataException or IOException)
        {
            Log.Warning($"Skipping sidecar '{sidecarPath}': {error.Message}");
            return false;
        }

        if (sidecar.Artifact is not { } artifact)
        {
            Log.Warning($"Skipping sidecar '{sidecarPath}': no artifact. Reimport the asset.");
            return false;
        }

        if (!AssetGuid.TryParse(sidecar.Guid, out AssetGuid guid) || !guid.IsValid)
        {
            Log.Warning($"Skipping sidecar '{sidecarPath}': missing or invalid guid.");
            return false;
        }

        if (!ImportedArtifact.TryVerifyFile(layout, artifact, sidecarPath, "prefab", out string artifactPath))
            return false;

        try
        {
            PrefabData data = JsonCodec.Decode<PrefabData>(
                File.ReadAllBytes(artifactPath),
                sidecarPath
            );
            if (data.Entities is null)
            {
                Log.Warning(
                    $"Skipping sidecar '{sidecarPath}': prefab artifact has no entity list."
                );
                return false;
            }

            int rootLocalId = SceneImporter.ValidateGraph(
                data.SchemaVersion,
                PrefabData.CurrentSchemaVersion,
                data.NextLocalId,
                data.Entities,
                sidecarPath,
                label: "Prefab",
                requireSingleRoot: true
            );

            if (
                data.Entities.Count != sidecar.EntityCount
                || rootLocalId != sidecar.RootLocalId
            )
            {
                Log.Warning(
                    $"Skipping sidecar '{sidecarPath}': prefab artifact does not round-trip the sidecar layout."
                );
                return false;
            }
        }
        catch (Exception error)
            when (error is InvalidDataException
                or IOException
                or UnauthorizedAccessException
                or ArgumentException
            )
        {
            Log.Warning(
                $"Skipping sidecar '{sidecarPath}': unreadable or inconsistent prefab artifact ({error.Message})."
            );
            return false;
        }

        string logicalPath = AssetPaths.ToProjectRelative(layout.ProjectRoot, sourcePath);

        entry = new AssetTableEntryData
        {
            Guid = guid.ToString(),
            Type = AssetTypeIds.Prefab.Value,
            Path = logicalPath,
            Artifact = ArtifactStore.RelativePath(artifact.Hash),
            Length = artifact.Length,
            Header = string.Empty,
        };
        return true;
    }
}
