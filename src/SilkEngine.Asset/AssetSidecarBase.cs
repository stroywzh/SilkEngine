using SilkEngine.Asset;
using SilkEngine.Core.AssetSystem.Content.Abstractions;

namespace SilkEngine.Core.AssetSystem.Content;

/// <summary>
/// Base abstract class for evety AssetSidecar, only data contained.
/// </summary>
internal abstract class AssetSidecarBase
{
    /// <summary>Schema version read from the document; defaults to the current version for new records.</summary>
    public abstract int SchemaVersion { get; init; }
    public abstract string AssetType { get; }
    public string Source { get; init; } = string.Empty;
    public string SourceHash { get; init; } = string.Empty;

    protected static string Shorten(string value) =>
        value.Length <= 12 ? value : value[..12] + "…";
}
