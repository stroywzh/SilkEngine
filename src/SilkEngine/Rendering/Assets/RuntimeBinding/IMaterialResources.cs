namespace SilkEngine.Rendering.Assets;

/// <summary>Render resource backed by a compiled material shader and texture.</summary>
/// 也许这个可以直接去掉，毕竟渲染端不一定会感知这样的组合根？
public interface IMaterialResource : IRuntimeBinding
{
    IShaderResource Shader{get;}
    ITextureResource Texture{get;}
}