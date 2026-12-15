using System.IO;
using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Editor.Asset.Abstractions;
using SilkEngine.Editor.Asset.Sidecars;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Editor.Asset.Importing.Formats.Material;

/// <summary>Importer for material sources (<c>.material</c> JSON documents).</summary>
internal sealed class MaterialAssetImporter : IAssetImporter
{
    /// <summary>Material file extension.</summary>
    public const string MaterialExtension = ".material";

    /// <inheritdoc />
    public string Extension => MaterialExtension;

    /// <inheritdoc />
    public AssetReferenceKind ReferenceKind => AssetReferenceKind.Material;

    /// <inheritdoc />
    public int ImportPriority => 1;

    /// <inheritdoc />
    public string ReadSidecarGuid(string sidecarPath) =>
        MaterialSidecar.Store.Read(sidecarPath).Guid;

    /// <inheritdoc />
    public AssetImportResult Import(string sourcePath, ProjectLayout layout, bool force) =>
        MaterialImporter.Import(sourcePath, layout, force);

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

        MaterialSidecar sidecar;
        try
        {
            sidecar = MaterialSidecar.Store.Read(sidecarPath);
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

        if (!ImportedArtifact.TryVerifyFile(layout, artifact, sidecarPath, "material", out string artifactPath))
            return false;

        try
        {
            MaterialData data = JsonCodec.Decode<MaterialData>(
                File.ReadAllBytes(artifactPath),
                sidecarPath
            );
            MaterialImporter.Validate(data, sidecarPath);

            if (
                !string.Equals(data.Shader, sidecar.ShaderGuid, StringComparison.Ordinal)
                || !string.Equals(
                    data.MainTexture,
                    sidecar.MainTextureGuid,
                    StringComparison.Ordinal
                )
            )
            {
                Log.Warning(
                    $"Skipping sidecar '{sidecarPath}': material artifact identities do not match the sidecar."
                );
                return false;
            }
        }
        catch (Exception error)
            when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Log.Warning(
                $"Skipping sidecar '{sidecarPath}': unreadable material artifact ({error.Message})."
            );
            return false;
        }

        string logicalPath = AssetPaths.ToProjectRelative(layout.ProjectRoot, sourcePath);

        entry = new AssetTableEntryData
        {
            Guid = guid.ToString(),
            Type = AssetTypeIds.Material.Value,
            Path = logicalPath,
            Artifact = ArtifactStore.RelativePath(artifact.Hash),
            Length = artifact.Length,
            Header = string.Empty,
        };
        return true;
    }
}
