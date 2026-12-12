namespace SilkEngine.Editor.Asset;

/// <summary>One source that failed to import.</summary>
public sealed record AssetImportFailure(string SourcePath, Exception Error)
{
    public override string ToString() => $"'{SourcePath}': {Error.Message}";
}
