namespace SilkEngine.Asset.DataStructure;

/// <summary>On-disk form of the asset table.</summary>
internal sealed class AssetTableData
{
    internal const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; init; }

    /// <summary>Editor build that wrote the table.</summary>
    public string EditorVersion { get; init; } = string.Empty;

    public List<AssetTableEntryData>? Assets { get; init; }
}

/// <summary>One asset row in the on-disk table.</summary>
internal sealed class AssetTableEntryData
{
    public string Guid { get; init; } = string.Empty;
    public byte Type { get; init; }
    public string Path { get; init; } = string.Empty;

    /// <summary>Artifact path relative to the artifact store root (<c>ab/cd/&lt;hex&gt;.bin</c>).</summary>
    public string Artifact { get; init; } = string.Empty;
    public long Length { get; init; }
    public string Header { get; init; } = string.Empty;
}
