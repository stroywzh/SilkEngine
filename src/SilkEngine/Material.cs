using SilkEngine.Asset;

namespace SilkEngine;

/// <summary>Runtime material asset: shader, base color and optional main texture references.</summary>
/// <remarks>The owning scene instance pins <see cref="Shader"/> and <see cref="MainTexture"/> together with the
/// material itself. Reading a material never compiles or uploads anything.</remarks>
public sealed class Material : AssetBase
{
    /// <inheritdoc />
    public override string AssetTypeName => AssetConstants.MaterialAssetName;

    /// <summary>Creates a material bound to its store-issued handle.</summary>
    internal Material(
        AssetHandle handle,
        AssetHandle<Shader> shader,
        AssetHandle<Texture> mainTexture,
        Color baseColor
    )
        : base(handle)
    {
        Shader = shader;
        MainTexture = mainTexture;
        BaseColor = baseColor;
    }

    /// <summary>Shader asset used by this material.</summary>
    public AssetHandle<Shader> Shader { get; }

    /// <summary>Main texture; invalid when the material is untextured.</summary>
    public AssetHandle<Texture> MainTexture { get; }

    /// <summary>RGBA base color tint of this material.</summary>
    public Color BaseColor { get; }
}
