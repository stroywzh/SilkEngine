using System.IO;
using System.Text;
using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Editor.Asset.Abstractions;
using SilkEngine.Editor.Asset.Sidecars;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Editor.Asset.Importing.Formats.Texture;

/// <summary>Importer for PNG texture sources.</summary>
internal sealed class PngAssetImporter : IAssetImporter
{
    /// <summary>PNG file extension.</summary>
    public const string PngExtension = ".png";

    /// <inheritdoc />
    public string Extension => PngExtension;

    /// <inheritdoc />
    public AssetReferenceKind ReferenceKind => AssetReferenceKind.Texture;

    /// <inheritdoc />
    public int ImportPriority => 0;

    /// <inheritdoc />
    public string ReadSidecarGuid(string sidecarPath) =>
        TextureSidecar.Store.Read(sidecarPath).Guid;

    /// <inheritdoc />
    public AssetImportResult Import(string sourcePath, ProjectLayout layout, bool force) =>
        TextureImporter.Import(sourcePath, layout, force);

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

        TextureSidecar sidecar;
        try
        {
            sidecar = TextureSidecar.Store.Read(sidecarPath);
        }
        catch (Exception error) when (error is InvalidDataException or IOException)
        {
            Log.Warning($"Skipping sidecar '{sidecarPath}': {error.Message}");
            return false;
        }

        if (sidecar.Artifact is not { } artifact)
        {
            Log.Warning(
                $"Skipping sidecar '{sidecarPath}': no artifact. Reimport the asset and rebuild the table "
                    + "(the runtime serializer no longer decodes sources)."
            );
            return false;
        }

        if (!AssetGuid.TryParse(sidecar.Guid, out AssetGuid guid) || !guid.IsValid)
        {
            Log.Warning($"Skipping sidecar '{sidecarPath}': missing or invalid guid.");
            return false;
        }

        string header = Encoding.UTF8.GetString(
            JsonCodec.Encode(sidecar.ToData(), humanReadable: false)
        );

        TextureData data;
        try
        {
            data = JsonCodec.Decode<TextureData>(Encoding.UTF8.GetBytes(header), sidecarPath);
        }
        catch (InvalidDataException error)
        {
            Log.Warning(
                $"Skipping sidecar '{sidecarPath}': unreadable texture header ({error.Message})."
            );
            return false;
        }

        if (!ImportedArtifact.TryVerifyFile(layout, artifact, sidecarPath, "texture", out _))
            return false;

        if (artifact.Length != data.ExpectedPayloadBytes)
        {
            Log.Warning(
                $"Skipping sidecar '{sidecarPath}': artifact has {artifact.Length} bytes, "
                    + $"expected {data.ExpectedPayloadBytes} for {data.Width}x{data.Height} RGBA32."
            );
            return false;
        }

        string logicalPath = AssetPaths.ToProjectRelative(layout.ProjectRoot, sourcePath);

        entry = new AssetTableEntryData
        {
            Guid = guid.ToString(),
            Type = AssetTypeIds.Texture.Value,
            Path = logicalPath,
            Artifact = ArtifactStore.RelativePath(artifact.Hash),
            Length = artifact.Length,
            Header = header,
        };
        return true;
    }
}
