using SilkEngine.Asset.DataStructure;
using SilkEngine.Editor.Asset.Importing;

namespace SilkEngine.Editor.Asset.Abstractions;

/// <summary>Imports one source format and builds the table entry the runtime reads.</summary>
internal interface IAssetImporter
{
    /// <summary>File extension handled by this importer, including the leading dot (for example <c>.png</c>).</summary>
    string Extension { get; }

    /// <summary>Imports the source at <paramref name="sourcePath"/>; throws when it cannot be imported.</summary>
    /// <param name="sourcePath">Absolute or project-relative source path.</param>
    /// <param name="layout">Project layout that locates the source, sidecar and artifact store.</param>
    /// <param name="force">Reimports even when the existing sidecar and artifact are already current.</param>
    AssetImportResult Import(string sourcePath, ProjectLayout layout, bool force);

    /// <summary>Reads the sidecar/artifact and produces the table entry; false skips the source.</summary>
    bool TryCreateEntry(ProjectLayout layout, string sourcePath, out AssetTableEntryData entry);
}
