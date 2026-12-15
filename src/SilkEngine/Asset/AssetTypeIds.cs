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

    /// <summary>Shader document: vertex and fragment GLSL source.</summary>
    public static readonly AssetTypeId Shader = new(2);

    /// <summary>Material document: shader and main texture identities plus the base color.</summary>
    public static readonly AssetTypeId Material = new(3);

    /// <summary>Scene document payload.</summary>
    public static readonly AssetTypeId Scene = new(4);

    /// <summary>Prefab object graph: entities and components with one root.</summary>
    public static readonly AssetTypeId Prefab = new(5);
}
