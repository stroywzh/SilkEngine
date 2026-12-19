namespace SilkEngine.Rendering.BuiltIn;

/// <summary>Graph resource keys and descriptions shared by the default Built-in passes.</summary>
public static class BuiltInGraphResources
{
    /// <summary>Color/depth target the default scene passes render into before it is blitted to the window.</summary>
    public static readonly GraphResourceKey SceneTarget = new("silkengine.builtin", "scene.target");

    /// <summary>Drawable-sized RGBA8 color plus depth description of <see cref="SceneTarget"/>.</summary>
    public static readonly GraphResourceDescription SceneTargetDescription = new(
        GraphResourceKind.RenderTarget,
        0,
        0,
        GraphPixelFormat.Rgba8,
        1
    );
}
