using SilkEngine.Asset;
using SilkEngine.Core.AssetSystem.Content;
using SilkEngine.Core.AssetSystem.Content.Abstractions;

namespace SilkEngine.Core.AssetSystem.Content.Transfer;

/// <summary>Reference to a content-addressed import artifact.</summary>
internal sealed record ArtifactRef
{
    public required string Hash { get; init; }
    public required long Length { get; init; }
}
