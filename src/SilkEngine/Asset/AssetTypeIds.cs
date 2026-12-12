namespace SilkEngine.Asset;

/// <summary>Stable numeric asset type stored in the asset table and matched to a serializer.</summary>
internal readonly record struct AssetTypeId(byte Value);

/// <summary>Built-in asset type identifiers.</summary>
internal static class AssetTypeIds
{
    /// <summary>Texture payload (RGBA32).</summary>
    public static readonly AssetTypeId Texture = new(0);

    /// <summary>Mesh payload: interleaved vertex bytes followed by index bytes.</summary>
    public static readonly AssetTypeId Mesh = new(1);

    /// <summary>Scene document payload; value 2 and 3 remain reserved.</summary>
    public static readonly AssetTypeId Scene = new(4);
}
