namespace SilkEngine.Asset;

/// <summary>One asset-table record resolved for the runtime.</summary>
internal sealed record AssetTableRecord(
    AssetGuid Guid,
    AssetTypeId Type,
    string Path,
    string Artifact,
    long Length,
    string Header
);
