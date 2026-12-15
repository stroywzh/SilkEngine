using SilkEngine.Asset;

namespace SilkEngine;

/// <summary>Draws the referenced mesh for its entity, optionally with an assigned material.</summary>
/// <remarks>The owning scene instance pins <see cref="Mesh"/>, <see cref="Material"/> and the material's shader and
/// main texture for as long as the instance is loaded.</remarks>
[ComponentType("silkengine.meshRenderer")]
public sealed class MeshRenderer : Component
{
    /// <summary>Mesh drawn for this entity.</summary>
    public AssetRef<Mesh> Mesh;

    /// <summary>Material used by this renderer; invalid selects the built-in default material.</summary>
    public AssetRef<Material> Material;

    public MeshRenderer(GameObject owner)
        : base(owner) { }
}
