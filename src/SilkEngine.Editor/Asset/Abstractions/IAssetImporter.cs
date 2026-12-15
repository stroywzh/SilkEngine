using SilkEngine.Asset.DataStructure;
using SilkEngine.Editor.Asset.Importing;

namespace SilkEngine.Editor.Asset.Abstractions;

/// <summary>Imports one source format and builds the table entry the runtime reads.</summary>
internal interface IAssetImporter
{
    /// <summary>File extension handled by this importer, including the leading dot (for example <c>.png</c>).</summary>
    string Extension { get; }

    /// <summary>Asset kind that references to this source resolve to.</summary>
    AssetReferenceKind ReferenceKind { get; }

    /// <summary>Import order; lower values run first so referenced sources are imported before their users.</summary>
    int ImportPriority { get; }

    /// <summary>Reads the persistent asset identity from the sidecar beside the source.</summary>
    /// <exception cref="InvalidDataException">The sidecar is unreadable or carries no valid identity.</exception>
    string ReadSidecarGuid(string sidecarPath);

    /// <summary>Imports the source at <paramref name="sourcePath"/>; throws when it cannot be imported.</summary>
    /// <param name="sourcePath">Absolute or project-relative source path.</param>
    /// <param name="layout">Project layout that locates the source, sidecar and artifact store.</param>
    /// <param name="force">Reimports even when the existing sidecar and artifact are already current.</param>
    AssetImportResult Import(string sourcePath, ProjectLayout layout, bool force);

    /// <summary>Reads the sidecar/artifact and produces the table entry; false skips the source.</summary>
    bool TryCreateEntry(ProjectLayout layout, string sourcePath, out AssetTableEntryData entry);
}
