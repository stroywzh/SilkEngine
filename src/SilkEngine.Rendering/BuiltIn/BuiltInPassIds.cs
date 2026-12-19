namespace SilkEngine.Rendering.BuiltIn;

/// <summary>Stable identities of the passes the built-in pipeline registers by default.</summary>
public static class BuiltInPassIds
{
    /// <summary>Identity of the built-in clear pass, registered at order index 100 by default.</summary>
    public static readonly RenderPassId Clear = new("silkengine.builtin", "clear");

    /// <summary>Identity of the built-in opaque scene pass, registered at order index 3000 by default.</summary>
    public static readonly RenderPassId Opaque = new("silkengine.builtin", "opaque");

    /// <summary>Identity of the built-in blit-to-window pass, registered at order index 10000 by default.</summary>
    public static readonly RenderPassId Present = new("silkengine.builtin", "present");
}
