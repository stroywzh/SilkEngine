using System.IO;
using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Editor.Asset.Abstractions;
using SilkEngine.Editor.Asset.Sidecars;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Editor.Asset.Importing.Formats.Shader;

/// <summary>Importer for two-stage shader sources (<c>.shader</c> JSON documents).</summary>
internal sealed class ShaderAssetImporter : IAssetImporter
{
    /// <summary>Shader file extension.</summary>
    public const string ShaderExtension = ".shader";

    /// <inheritdoc />
    public string Extension => ShaderExtension;

    /// <inheritdoc />
    public AssetReferenceKind ReferenceKind => AssetReferenceKind.Shader;

    /// <inheritdoc />
    public int ImportPriority => 0;

    /// <inheritdoc />
    public string ReadSidecarGuid(string sidecarPath) =>
        ShaderSidecar.Store.Read(sidecarPath).Guid;

    /// <inheritdoc />
    public AssetImportResult Import(string sourcePath, ProjectLayout layout, bool force) =>
        ShaderImporter.Import(sourcePath, layout, force);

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

        ShaderSidecar sidecar;
        try
        {
            sidecar = ShaderSidecar.Store.Read(sidecarPath);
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

        if (!ImportedArtifact.TryVerifyFile(layout, artifact, sidecarPath, "shader", out string artifactPath))
            return false;

        try
        {
            ShaderData data = JsonCodec.Decode<ShaderData>(
                File.ReadAllBytes(artifactPath),
                sidecarPath
            );
            ShaderImporter.Validate(data, sidecarPath);
        }
        catch (Exception error)
            when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Log.Warning(
                $"Skipping sidecar '{sidecarPath}': unreadable shader artifact ({error.Message})."
            );
            return false;
        }

        string logicalPath = AssetPaths.ToProjectRelative(layout.ProjectRoot, sourcePath);

        entry = new AssetTableEntryData
        {
            Guid = guid.ToString(),
            Type = AssetTypeIds.Shader.Value,
            Path = logicalPath,
            Artifact = ArtifactStore.RelativePath(artifact.Hash),
            Length = artifact.Length,
            Header = string.Empty,
        };
        return true;
    }
}
