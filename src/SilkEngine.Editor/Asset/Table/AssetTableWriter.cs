using System.IO;
using SilkEngine.Asset;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Infrastructure.IO;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Editor.Asset.Table;

/// <summary>Writes the runtime asset table document.</summary>
internal static class AssetTableWriter
{
    // Table format owner is the editor; the runtime only reads it.
    private const string EditorVersion = "0.1.0";

    /// <summary>Atomically writes <paramref name="assets"/> as the current table schema under the library layout.</summary>
    public static void Write(AssetLibraryLayout layout, IEnumerable<AssetTableEntryData> assets)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(assets);

        Directory.CreateDirectory(layout.LibraryRoot);
        Directory.CreateDirectory(layout.ArtifactsRoot);

        var document = new AssetTableData
        {
            SchemaVersion = AssetTableData.CurrentSchemaVersion,
            EditorVersion = EditorVersion,
            Assets = assets.OrderBy(static entry => entry.Path, StringComparer.Ordinal).ToList(),
        };
        byte[] content = JsonCodec.Encode(document, humanReadable: false);

        AtomicFile.WriteAllBytes(layout.TablePath, content, overwrite: true);
    }
}
