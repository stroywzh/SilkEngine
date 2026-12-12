using System.IO;
using SilkEngine.Asset;
using SilkEngine.Core.IO;
using SilkEngine.Editor.Asset.Importing.Decoding.Png;
using SilkEngine.Editor.Asset.Sidecars;
using SilkEngine.Serialization;

namespace SilkEngine.Editor.Asset.Importing;

/// <summary>Imports PNG texture sources into the project's artifact store and sidecar (schema v2).</summary>
internal static class TextureImporter
{
    /// <summary>Importer version.</summary>
    public const int ImporterVersion = TextureSidecar.CurrentImporterVersion;

    /// <summary>Imports the source PNG with the default settings (sRGB).</summary>
    public static AssetImportResult Import(string sourcePath) =>
        Import(sourcePath, ProjectLayout.FromSourcePath(sourcePath));

    /// <summary>Imports the source PNG using the project layout for the artifact store.</summary>
    public static AssetImportResult Import(string sourcePath, ProjectLayout layout) =>
        Import(sourcePath, new TextureImportSettings(), layout, force: false);

    /// <summary>Imports the source PNG with explicit settings.</summary>
    public static AssetImportResult Import(string sourcePath, TextureImportSettings settings) =>
        Import(sourcePath, settings, ProjectLayout.FromSourcePath(sourcePath), force: false);

    /// <summary>Imports the source PNG with the default settings; <paramref name="force"/> skips the up-to-date check.</summary>
    public static AssetImportResult Import(string sourcePath, ProjectLayout layout, bool force) =>
        Import(sourcePath, new TextureImportSettings(), layout, force);

    /// <summary>Imports the source PNG with explicit settings and project layout.</summary>
    public static AssetImportResult Import(
        string sourcePath,
        TextureImportSettings settings,
        ProjectLayout layout,
        bool force
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(layout);

        string fullSourcePath = Path.GetFullPath(sourcePath);
        if (!File.Exists(fullSourcePath))
            throw new FileNotFoundException(
                $"Source PNG not found: '{sourcePath}'.",
                fullSourcePath
            );

        string sourceName = Path.GetFileName(fullSourcePath);
        string sourceHash = ContentHash.Sha256(fullSourcePath);
        string settingsHash = ContentHash.Sha256(JsonCodec.Encode(settings, humanReadable: false));
        string sidecarPath = SidecarPath.ForSource(fullSourcePath);

        TextureSidecar? existing = LoadExisting(sidecarPath, out string? sidecarWarning);
        if (
            !force
            && existing is not null
            && IsUpToDate(sidecarPath, layout, existing, sourceName, sourceHash, settingsHash)
        )
        {
            return new AssetImportResult(
                fullSourcePath,
                sidecarPath,
                existing.AssetType,
                existing.ToString(),
                Changed: false
            );
        }

        PngDecodedImage decoded;
        using (var stream = File.OpenRead(fullSourcePath))
            decoded = PngDecoder.Decode(stream);

        // Order: materialize the artifact before writing the sidecar, so the sidecar never points at missing bytes.
        ArtifactRef artifact = ArtifactStore.Write(layout.Library, decoded.Rgba32);

        // A GUID is generated only when no usable one exists: reimports, setting changes and importer upgrades
        // must keep the identity.
        string guid =
            existing is not null
            && AssetGuid.TryParse(existing.Guid, out AssetGuid existingGuid)
            && existingGuid.IsValid
                ? existingGuid.ToString()
                : AssetGuidFactory.NewText();

        var sidecar = new TextureSidecar
        {
            Source = sourceName,
            SourceHash = sourceHash,
            Guid = guid,
            ImportSettingsHash = settingsHash,
            Artifact = artifact,
            Width = decoded.Width,
            Height = decoded.Height,
            Format = TextureFormat.RGBA32,
            ColorSpace = settings.Srgb ? TextureColorSpace.SRGB : TextureColorSpace.Linear,
            MipCount = 1,
            ImportSettings = settings,
        };

        TextureSidecar.Store.Write(sidecarPath, sidecar);

        return new AssetImportResult(
            fullSourcePath,
            sidecarPath,
            sidecar.AssetType,
            sidecar.ToString(),
            Changed: true,
            Warnings: sidecarWarning is null ? null : [sidecarWarning]
        );
    }

    // A missing or corrupt sidecar both mean "reimport": that is the importer's policy, not reader tolerance.
    // The reader itself still throws.
    private static TextureSidecar? LoadExisting(string sidecarPath, out string? warning)
    {
        warning = null;
        if (!File.Exists(sidecarPath))
            return null;

        try
        {
            return TextureSidecar.Store.Read(sidecarPath);
        }
        catch (InvalidDataException error)
        {
            warning = $"existing sidecar was unreadable and is rebuilt ({error.Message})";
            return null;
        }
    }

    // Importer policy: a current-schema sidecar with a valid GUID, an existing artifact and matching
    // source/settings/importer data is reused without decoding.
    private static bool IsUpToDate(
        string sidecarPath,
        ProjectLayout layout,
        TextureSidecar existing,
        string sourceName,
        string sourceHash,
        string settingsHash
    )
    {
        // Schema v2 sidecars must carry an artifact; a v2 record with artifact: null is completed by a reimport.
        return existing.SchemaVersion == TextureSidecar.CurrentSchemaVersion
            && existing.Artifact is { } artifact
            && ArtifactStore.Exists(layout.Library, artifact)
            && AssetGuid.TryParse(existing.Guid, out AssetGuid guid)
            && guid.IsValid
            && string.Equals(
                existing.ImportSettingsHash,
                settingsHash,
                StringComparison.OrdinalIgnoreCase
            )
            && string.Equals(
                existing.Importer,
                TextureSidecar.PngImporterName,
                StringComparison.Ordinal
            )
            && existing.ImporterVersion == TextureSidecar.CurrentImporterVersion
            && string.Equals(existing.Source, sourceName, StringComparison.Ordinal)
            && string.Equals(existing.SourceHash, sourceHash, StringComparison.OrdinalIgnoreCase)
            && existing.Format == TextureFormat.RGBA32
            && existing.MipCount == 1
            && existing.Width > 0
            && existing.Height > 0;
    }
}
