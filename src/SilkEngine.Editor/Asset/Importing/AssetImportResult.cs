namespace SilkEngine.Editor.Asset.Importing;

/// <summary>One import outcome: paths, asset type, human-readable details and whether anything was written.</summary>
internal sealed record AssetImportResult(
    string SourcePath,
    string SidecarPath,
    string AssetType,
    string Summary,
    bool Changed,
    IReadOnlyList<string>? Warnings = null
)
{
    public override string ToString() =>
        $"{AssetType} '{Path.GetFileName(SidecarPath)}' changed={Changed}"
        + (Warnings is { Count: > 0 } ? $" warnings={Warnings.Count}" : string.Empty);
}
