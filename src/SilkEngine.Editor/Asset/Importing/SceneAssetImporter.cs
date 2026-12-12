using System.IO;
using System.Text;
using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Editor.Asset.Abstractions;
using SilkEngine.Editor.Asset.Sidecars;
using SilkEngine.Serialization;

namespace SilkEngine.Editor.Asset.Importing;

/// <summary>Importer for scene documents (<c>.scene</c> JSON).</summary>
internal sealed class SceneAssetImporter : IAssetImporter
{
    /// <summary>Scene file extension.</summary>
    public const string SceneExtension = ".scene";

    /// <inheritdoc />
    public string Extension => SceneExtension;

    /// <inheritdoc />
    public AssetImportResult Import(string sourcePath, ProjectLayout layout, bool force) =>
        SceneImporter.Import(sourcePath, layout, force);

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

        SceneSidecar sidecar;
        try
        {
            sidecar = SceneSidecar.Store.Read(sidecarPath);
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

        string header = Encoding.UTF8.GetString(
            JsonCodec.Encode(
                new SceneHeaderData { EntityCount = sidecar.EntityCount },
                humanReadable: false
            )
        );

        SceneHeaderData headerData;
        try
        {
            headerData = JsonCodec.Decode<SceneHeaderData>(
                Encoding.UTF8.GetBytes(header),
                sidecarPath
            );
        }
        catch (InvalidDataException error)
        {
            Log.Warning(
                $"Skipping sidecar '{sidecarPath}': unreadable scene header ({error.Message})."
            );
            return false;
        }

        if (headerData.EntityCount != sidecar.EntityCount)
        {
            Log.Warning(
                $"Skipping sidecar '{sidecarPath}': scene header does not round-trip the entity count."
            );
            return false;
        }

        string artifactPath;
        long artifactLength;
        try
        {
            artifactPath = layout.Library.ArtifactPathFromRelative(
                ArtifactStore.RelativePath(artifact.Hash)
            );
            var info = new FileInfo(artifactPath);
            if (!info.Exists)
            {
                Log.Warning($"Skipping sidecar '{sidecarPath}': scene artifact is missing.");
                return false;
            }

            artifactLength = info.Length;
        }
        catch (Exception error)
            when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Warning($"Skipping sidecar '{sidecarPath}': {error.Message}");
            return false;
        }

        if (artifactLength != artifact.Length)
        {
            Log.Warning(
                $"Skipping sidecar '{sidecarPath}': artifact has {artifactLength} bytes, "
                    + $"expected {artifact.Length}."
            );
            return false;
        }

        SceneData scene;
        try
        {
            scene = JsonCodec.Decode<SceneData>(
                File.ReadAllBytes(artifactPath),
                sidecarPath
            );
        }
        catch (Exception error) when (error is InvalidDataException or IOException)
        {
            Log.Warning(
                $"Skipping sidecar '{sidecarPath}': unreadable scene artifact ({error.Message})."
            );
            return false;
        }

        if (scene.Entities is null || scene.Entities.Count != sidecar.EntityCount)
        {
            Log.Warning(
                $"Skipping sidecar '{sidecarPath}': scene artifact has "
                    + $"{scene.Entities?.Count ?? 0} entities, expected {sidecar.EntityCount}."
            );
            return false;
        }

        string logicalPath = AssetPaths.ToProjectRelative(layout.ProjectRoot, sourcePath);

        entry = new AssetTableEntryData
        {
            Guid = guid.ToString(),
            Type = AssetTypeIds.Scene.Value,
            Path = logicalPath,
            Artifact = ArtifactStore.RelativePath(artifact.Hash),
            Length = artifact.Length,
            Header = header,
        };
        return true;
    }
}
