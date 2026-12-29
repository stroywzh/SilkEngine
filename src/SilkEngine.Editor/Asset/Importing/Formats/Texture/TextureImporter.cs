using System.IO;
using SilkEngine.Asset;
using SilkEngine.Infrastructure.IO;
using SilkEngine.Editor.Asset.Importing.Formats.Texture.Decoding.Png;
using SilkEngine.Editor.Asset.Sidecars;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Editor.Asset.Importing.Formats.Texture;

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
        Import(sourcePath, layout, force: false);

    /// <summary>Imports the source PNG with explicit settings.</summary>
    public static AssetImportResult Import(string sourcePath, TextureImportSettings settings) =>
        Import(sourcePath, settings, ProjectLayout.FromSourcePath(sourcePath), force: false);

    /// <summary>Imports the source PNG with the default settings; <paramref name="force"/> skips the up-to-date check.</summary>
    public static AssetImportResult Import(string sourcePath, ProjectLayout layout, bool force) =>
        Import(sourcePath, null, layout, force);

    /// <summary>Imports the source PNG with explicit settings and project layout.</summary>
    public static AssetImportResult Import(
        string sourcePath,
        TextureImportSettings? requestedSettings,
        ProjectLayout layout,
        bool force
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(layout);

        AssetImportPipeline<TextureSidecar> import = AssetImportPipeline<TextureSidecar>.Begin(
            sourcePath,
            "PNG",
            layout,
            TextureSidecar.Store
        );
        var settings =
            requestedSettings
            ?? (
                import.Existing is { } previous
                    ? previous.ImportSettings
                        ?? throw new InvalidDataException(
                            $"Missing importSettings in '{import.SidecarFilePath}'."
                        )
                    : new TextureImportSettings()
            );
        string settingsHash = ContentHash.Sha256(JsonCodec.Encode(settings, humanReadable: false));

        // Importer policy: a current-schema sidecar with a valid GUID, an existing artifact and matching
        // source/settings/importer data is reused without decoding.
        if (
            !force
            && import.Existing is { } existing
            && import.IsCurrent(
                existing,
                TextureSidecar.CurrentSchemaVersion,
                TextureSidecar.PngImporterName,
                TextureSidecar.CurrentImporterVersion
            )
            && string.Equals(
                existing.ImportSettingsHash,
                settingsHash,
                StringComparison.OrdinalIgnoreCase
            )
            && existing.Format == TextureFormat.RGBA32
            && existing.MipCount == 1
            && existing.Width > 0
            && existing.Height > 0
        )
        {
            return import.Current(existing);
        }

        PngDecodedImage decoded;
        using (var stream = File.OpenRead(import.FullSourcePath))
            decoded = PngDecoder.Decode(stream);

        return import.Commit(
            decoded.Rgba32,
            (guid, artifact) =>
                new TextureSidecar
                {
                    Source = import.SourceName,
                    SourceHash = import.SourceHash,
                    Guid = guid,
                    ImportSettingsHash = settingsHash,
                    Artifact = artifact,
                    Width = decoded.Width,
                    Height = decoded.Height,
                    Format = TextureFormat.RGBA32,
                    ColorSpace = settings.Srgb ? TextureColorSpace.SRGB : TextureColorSpace.Linear,
                    MipCount = 1,
                    ImportSettings = settings,
                }
        );
    }
}
