namespace SilkEngine.Editor.Asset;

/// <summary>Inputs for <see cref="AssetEditor.Import(AssetImportRequest)"/>.</summary>
public sealed class AssetImportRequest
{
    /// <summary>Project root whose <c>Assets/</c> and <c>Library/</c> folders are used.</summary>
    public required string ProjectRoot { get; init; }

    /// <summary>How sources that fail are treated; defaults to <see cref="AssetImportMode.BestEffort"/>.</summary>
    public AssetImportMode Mode { get; init; } = AssetImportMode.BestEffort;

    /// <summary>Reimports every source instead of trusting an up-to-date sidecar and artifact.</summary>
    public bool Force { get; init; }
}
