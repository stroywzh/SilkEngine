using System.IO;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;

namespace SilkEngine.Core.AssetSystem.Runtime;

/// <summary>Asset table and serializer resolution for load requests; owns no lifecycle or refcount state.</summary>
/// <remarks>The asset table is attached once during startup. Serializers are frozen by <see cref="Initialize"/>
/// after registration, so an early load cannot resolve an empty table.</remarks>
internal sealed class AssetResolver
{
    private Dictionary<AssetTypeId, IAssetSerializer> _serializers = new();
    private int _initialized;
    private AssetTableCatalog? _catalog;

    internal bool IsInitialized => Volatile.Read(ref _initialized) != 0;

    /// <summary>Attaches the read-only asset table used to resolve records and artifact paths.</summary>
    internal void AttachCatalog(AssetTableCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        Volatile.Write(ref _catalog, catalog);
    }

    /// <summary>Freezes the serializer map after the startup registration phase.</summary>
    internal void Initialize()
    {
        _serializers = new Dictionary<AssetTypeId, IAssetSerializer>(Application.AssetSerializers);
        Volatile.Write(ref _initialized, 1);
    }

    /// <summary>Resolves the serializer registered for <paramref name="type"/>.</summary>
    internal IAssetSerializer ResolveSerializer(AssetTypeId type)
    {
        if (Volatile.Read(ref _initialized) == 0)
        {
            throw new InvalidOperationException(
                "The asset pipeline is not initialized; the asset table must be loaded before loading assets."
            );
        }

        if (_serializers.TryGetValue(type, out IAssetSerializer? serializer))
            return serializer;

        throw new NotSupportedException(
            $"No asset serializer is registered for asset type {type.Value}. Register it before the engine starts."
        );
    }

    /// <summary>Resolves the table record for a project-relative logical path.</summary>
    /// <exception cref="AssetLoadException">No table is loaded, or the path is not in it.</exception>
    internal AssetTableRecord ResolveRecord(string path)
    {
        AssetTableCatalog catalog = RequireCatalog();
        if (catalog.TryGet(path, out AssetTableRecord record))
            return record;

        throw new AssetLoadException(
            AssetLoadFailure.EntryMissing,
            $"Asset '{path}' is not in the asset table. Use a project-relative path "
                + "(for example 'Assets/Image.png') or an asset GUID; reimport it with the editor if needed."
        );
    }

    /// <summary>Resolves the table record for a persistent identity.</summary>
    /// <exception cref="AssetLoadException">No table is loaded, or the identity is not in it.</exception>
    internal AssetTableRecord ResolveRecord(AssetGuid guid)
    {
        AssetTableCatalog catalog = RequireCatalog();
        if (catalog.TryGet(guid, out AssetTableRecord record))
            return record;

        throw new AssetLoadException(
            AssetLoadFailure.EntryMissing,
            $"Asset GUID '{guid}' is not in the asset table. Reimport it with the editor if needed."
        );
    }

    /// <summary>Resolves the artifact path and header for a project-relative logical path.</summary>
    /// <exception cref="AssetLoadException">No table is loaded, or the path is not in it.</exception>
    internal AssetLoadSource ResolveSource(string sourcePath) =>
        ResolveSource(ResolveRecord(sourcePath));

    /// <summary>Resolves the artifact path and header for a persistent identity.</summary>
    /// <exception cref="AssetLoadException">No table is loaded, or the identity is not in it.</exception>
    internal AssetLoadSource ResolveSource(AssetGuid guid) => ResolveSource(ResolveRecord(guid));

    /// <summary>Resolves the artifact path and header for <paramref name="record"/>.</summary>
    /// <exception cref="AssetLoadException">The record is no longer in the table, or its artifact path is invalid.</exception>
    internal AssetLoadSource ResolveSource(AssetTableRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        AssetTableCatalog catalog = RequireCatalog();
        try
        {
            if (catalog.TryGetSource(record.Guid, out AssetLoadSource source))
                return source;
        }
        catch (InvalidDataException error)
        {
            throw new AssetLoadException(
                AssetLoadFailure.ArtifactMissing,
                $"Asset '{record.Path}' has an invalid artifact path '{record.Artifact}': {error.Message}",
                error
            );
        }

        throw new AssetLoadException(
            AssetLoadFailure.EntryMissing,
            $"Asset '{record.Path}' is no longer in the asset table."
        );
    }

    private AssetTableCatalog RequireCatalog() =>
        Volatile.Read(ref _catalog)
        ?? throw new AssetLoadException(
            AssetLoadFailure.TableUnavailable,
            "No asset table is loaded; assets cannot be resolved until it is."
        );
}
