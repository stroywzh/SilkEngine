using System.IO;
using SilkEngine.Editor.Asset.Abstractions;

namespace SilkEngine.Editor.Asset.Importing;

/// <summary>One source file under <c>Assets/</c> plus the importer registered for its extension.</summary>
internal readonly record struct DiscoveredAsset(string SourcePath, IAssetImporter Importer);

/// <summary>Finds content under a project's <c>Assets/</c> folder using the importer registry.</summary>
/// <remarks>Every file whose extension has a registered importer is content; file names are never special-cased.</remarks>
internal static class AssetScanner
{
    /// <summary>Returns every source under the layout's <c>Assets/</c> whose extension has a registered importer.</summary>
    /// <remarks>Returns empty when the folder does not exist. Importers must be registered before scanning.</remarks>
    public static IReadOnlyList<DiscoveredAsset> Scan(ProjectLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var discovered = new List<DiscoveredAsset>();
        if (!Directory.Exists(layout.AssetsRoot))
            return discovered;

        foreach (
            string sourcePath in Directory.EnumerateFiles(
                layout.AssetsRoot,
                "*",
                SearchOption.AllDirectories
            )
        )
        {
            if (
                AssetImporterRegistry.TryGet(
                    Path.GetExtension(sourcePath),
                    out IAssetImporter importer
                )
            )
            {
                discovered.Add(new DiscoveredAsset(sourcePath, importer));
            }
        }

        return discovered;
    }

    /// <summary>Convenience overload for tools/tests: derives the layout from a project root.</summary>
    public static IReadOnlyList<DiscoveredAsset> Scan(string projectRoot) =>
        Scan(ProjectLayout.Create(projectRoot));
}
