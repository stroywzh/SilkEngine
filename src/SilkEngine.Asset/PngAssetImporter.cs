using SilkEngine.Asset;
using SilkEngine.Core.AssetSystem.Content.Abstractions;

namespace SilkEngine.Core.AssetSystem.Content;

/// <summary>Importer for PNG texture sources.</summary>
internal sealed class PngAssetImporter : Abstractions.IAssetImporter
{
    /// <summary>PNG file extension.</summary>
    public const string PngExtension = ".png";

    /// <inheritdoc />
    public string Extension => PngExtension;

    /// <inheritdoc />
    public AssetImportResult Import(string sourcePath, ContentLayout layout) =>
        TextureImporter.Import(sourcePath, layout);
}
