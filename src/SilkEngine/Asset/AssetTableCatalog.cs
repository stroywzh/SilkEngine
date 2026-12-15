using System.IO;
using SilkEngine.Asset.DataStructure;
using SilkEngine.Infrastructure.IO;
using SilkEngine.Infrastructure.Serialization;

namespace SilkEngine.Asset;

/// <summary>Read-only index of the project's imported assets, opened from the asset library.</summary>
/// <remarks>Runtime reader for the table the asset editor writes; a stale or missing table means no assets.
/// Paths are project-relative logical paths, never absolute file-system paths.</remarks>
internal sealed class AssetTableCatalog
{
    private readonly AssetLibraryLayout _layout;
    private readonly Dictionary<AssetGuid, AssetTableRecord> _records;
    private readonly Dictionary<string, AssetTableRecord> _byPath;

    private AssetTableCatalog(
        AssetLibraryLayout layout,
        IEnumerable<AssetTableRecord> records,
        bool strict
    )
    {
        _layout = layout;
        _records = new Dictionary<AssetGuid, AssetTableRecord>();
        _byPath = new Dictionary<string, AssetTableRecord>(PathUtil.Comparer);

        foreach (AssetTableRecord record in records)
            Add(record, strict);
    }

    /// <summary>Number of indexed assets.</summary>
    public int Count => _records.Count;

    /// <summary>Indexed assets.</summary>
    public IReadOnlyCollection<AssetTableRecord> Entries => _records.Values;

    /// <summary>Loads the table under <paramref name="layout"/>.</summary>
    /// <exception cref="InvalidDataException">The table is malformed, its schema version is unsupported, or a
    /// duplicate entry is found in strict mode.</exception>
    public static AssetTableCatalog Open(AssetLibraryLayout layout, bool strict = false)
    {
        ArgumentNullException.ThrowIfNull(layout);

        AssetTableData data = JsonCodec.Decode<AssetTableData>(
            File.ReadAllBytes(layout.TablePath),
            layout.TablePath
        );

        if (data.SchemaVersion != AssetTableData.CurrentSchemaVersion)
            throw new InvalidDataException(
                $"Unsupported asset table schemaVersion {data.SchemaVersion} in '{layout.TablePath}' "
                    + $"(expected {AssetTableData.CurrentSchemaVersion})."
            );

        var records = new List<AssetTableRecord>();
        foreach (AssetTableEntryData entryData in data.Assets ?? [])
        {
            if (!AssetGuid.TryParse(entryData.Guid, out AssetGuid guid) || !guid.IsValid)
            {
                Log.Warning(
                    $"Skipping asset table entry for '{entryData.Path}': missing or invalid guid."
                );
                continue;
            }

            if (!AssetPaths.TryNormalizeLogical(entryData.Path, out string logicalPath))
            {
                Log.Warning($"Skipping asset table entry '{entryData.Path}': missing or invalid path.");
                continue;
            }

            records.Add(
                new AssetTableRecord(
                    guid,
                    new AssetTypeId(entryData.Type),
                    logicalPath,
                    entryData.Artifact,
                    entryData.Length,
                    entryData.Header
                )
            );
        }

        return new AssetTableCatalog(layout, records, strict);
    }

    /// <summary>Finds an asset by persistent identity.</summary>
    public bool TryGet(AssetGuid guid, out AssetTableRecord record) =>
        _records.TryGetValue(guid, out record!);

    /// <summary>Finds an asset by project-relative logical path; absolute paths are not resolvable.</summary>
    public bool TryGet(string path, out AssetTableRecord record)
    {
        record = null!;
        return AssetPaths.TryNormalizeLogical(path, out string logicalPath)
            && _byPath.TryGetValue(logicalPath, out record!);
    }

    /// <summary>Resolves everything a serializer needs for the asset with the given identity.</summary>
    public bool TryGetSource(AssetGuid guid, out AssetLoadSource source)
    {
        if (!TryGet(guid, out AssetTableRecord record))
        {
            source = default;
            return false;
        }

        source = CreateSource(record);
        return true;
    }

    /// <summary>Resolves everything a serializer needs for the asset at the given logical path.</summary>
    public bool TryGetSource(string path, out AssetLoadSource source)
    {
        if (!TryGet(path, out AssetTableRecord record))
        {
            source = default;
            return false;
        }

        source = CreateSource(record);
        return true;
    }

    private void Add(AssetTableRecord record, bool strict)
    {
        if (_records.ContainsKey(record.Guid))
        {
            ReportDuplicate(
                $"Asset table entry for '{record.Path}' reuses guid '{record.Guid}'.",
                strict
            );
            return;
        }

        if (_byPath.ContainsKey(record.Path))
        {
            ReportDuplicate(
                $"Asset table path '{record.Path}' is registered more than once.",
                strict
            );
            return;
        }

        _records.Add(record.Guid, record);
        _byPath.Add(record.Path, record);
    }

    private static void ReportDuplicate(string message, bool strict)
    {
        if (strict)
            throw new InvalidDataException(message);

        Log.Warning($"{message} Keeping the first entry.");
    }

    private AssetLoadSource CreateSource(AssetTableRecord record) =>
        new(
            record.Guid,
            record.Type,
            _layout.ArtifactPathFromRelative(record.Artifact),
            record.Header,
            record.Path
        );
}
