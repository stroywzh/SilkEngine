namespace SilkEngine.Editor.Asset;

/// <summary>Inputs for <see cref="AssetEditor.Import(AssetImportRequest)"/>.</summary>
public sealed class AssetImportRequest
{
    /// <summary>Project root whose <c>Assets/</c> folder (sources and sidecars) is used.</summary>
    public required string ProjectRoot { get; init; }

    /// <summary>Root for derived artifacts and the table; defaults to <c>&lt;ProjectRoot&gt;/Library</c>.</summary>
    public string? LibraryRoot { get; init; }

    /// <summary>How sources that fail are treated; defaults to <see cref="AssetImportMode.BestEffort"/>.</summary>
    public AssetImportMode Mode { get; init; } = AssetImportMode.BestEffort;

    /// <summary>Reimports every source instead of trusting an up-to-date sidecar and artifact.</summary>
    public bool Force { get; init; }
}
