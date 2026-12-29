using SilkEngine.Asset;
namespace SilkEngine.Rendering;

/// <summary>Mesh instance captured for one frame: geometry and material identities plus its world transform.</summary>
public readonly record struct MeshFrameRecord(
    AssetHandle<Mesh> Mesh,
    AssetHandle<Material> Material,
    Float4x4 World
);

/// <summary>Read-only material values captured on the main thread for one frame.</summary>
public readonly record struct MaterialFrameRecord(
    AssetHandle<Material> Material,
    AssetHandle<Shader> Shader,
    AssetHandle<Texture> MainTexture,
    Color BaseColor
);
