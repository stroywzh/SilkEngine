namespace SilkEngine.Asset;

/// <summary>Stable names of the asset project layout; shared by the engine, content pipeline and tools.</summary>
internal static class AssetConstants
{
    /// <summary>Sidecar suffix appended to a source file name.</summary>
    public const string AssetExtensionName = ".asset";

    /// <summary>Folder under the project root that contains content sources and sidecars.</summary>
    public const string AssetsFolderName = "Assets";

    /// <summary>Derived-data folder under the project root.</summary>
    public const string LibraryFolderName = "Library";

    /// <summary>Content-addressed imported artifacts folder under <see cref="LibraryFolderName"/>.</summary>
    public const string ArtifactsFolderName = "artifacts";

    /// <summary>Catalog index file name under <see cref="LibraryFolderName"/>.</summary>
    public const string CatalogFileName = "index.json";

    /// <summary>Imported artifact file suffix.</summary>
    public const string ArtifactExtensionName = ".bin";
    
    internal const string TextureAssetName = "texture";
    internal const string MeshAssetName = "mesh";
    internal const string ShaderAssetName = "shader";
    internal const string MaterialAssetName = "material";
    internal const string SceneAssetName = "scene";
    internal const string PrefabAssetName = "prefab";
}
// 之后可以使用这个去替代const的str
internal static class AssetType
{
    internal const byte Texture = 0;
    internal const byte Mesh = 1;

}